# CrewPickup: technical design

CrewPickup is the service specified in docs/specification.md. It doesn't add rules.

The stack is C# on ASP.NET Core, .NET 10, PostgreSQL 16, and Entity Framework Core. The solution runs 1 database, 1 API process, and FlightFeed.

## 1. Solution shape

```
CrewPickup.slnx
src/CrewPickup.Core/          rules only
src/CrewPickup.Api/           HTTP, EF Core, startup seed
src/CrewPickup.FlightFeed/    posts flight_updates.json in file order
tests/CrewPickup.Tests/       rule tests, plus one test through the API
docker-compose.yml
Dockerfile
assignment/TAKE_HOME.md
assignment/trips.json
assignment/flight_updates.json
docs/specification.md
docs/technical-design.md
```

The rules live in CrewPickup.Core so the webhook, the stale check, and the tests call the same code. The API project is the only place that knows about HTTP and PostgreSQL. FlightFeed is a console that talks to the API over HTTP, the same way the feed would.

market, airport, hotel, and crewCount are stored on the trip row so the loader doesn't drop fields. Queries and rules don't read them, and the HTTP responses leave them out.

## 2. The one rule engine

All pickup, history, and stale behavior goes through 3 methods in CrewPickup.Core:

```csharp
static FlightApplyResult Apply(FlightSnapshot flight, FlightMessage message);

static SyncSnapshot Replay(
    IReadOnlyList<TripSeed> trips,
    IReadOnlyList<FlightMessage> messagesInArrivalOrder);

static IReadOnlyList<StaleTrip> FindStale(
    IReadOnlyList<TripSeed> trips,
    IReadOnlyList<FlightMessage> messagesInArrivalOrder,
    DateTimeOffset asOf);
```

Apply handles one new message for one flight. The snapshot carries the flight watermark and every trip with that flight number and flight date, including the pickup and cancellation flag currently stored. It returns the new watermark, the changes to each trip, and the history entries to append. It assumes the caller has already rejected a malformed body and a duplicate updateId.

Replay starts from the booked trips (pickup from trips.json, cancelled = false, empty history) and calls Apply once per message, in the order given. A message that doesn't match any trip is skipped inside Replay after the caller has recorded the id. This is how section 12 of the specification is produced, and it is the method that the tests assert against the JSON files.

FindStale keeps only messages with sourceTimestamp <= asOf. It keeps their arrival order. It runs Replay on that shorter list, then applies the stale rule to the resulting pickups. It reads the booked pickup. It doesn't read the live pickup column. A message produced after asOf can sit earlier in the file than an older message. Leaving it out of this `Replay` lets the older message count at 20:00.

Apply ignores a message when sourceTimestamp < watermark. An equal source time is applied. SCHEDULED and DELAYED share the formula. A manual trip gets a skipped history entry and keeps its pickup. A CANCELLED message records cancelled from false to true when the flag flips, and doesn't change the pickup. A later SCHEDULED or DELAYED message on a cancelled trip records cancelled from true to false, then a pickupTime entry when the formula returns a different instant. When 1 message writes 2 entries, the flag entry is first and the pickup or skip entry is second.

History from / to values are instants for pickupTime and skipped, and booleans for cancelled.

## 3. Database

The database is PostgreSQL. Times are timestamptz, stored and read as UTC. Flight dates are date. Entity Framework Core owns the schema through 1 migration.

### trips

- trip_id: Type text, primary key
- flight_number: Type text, required
- flight_date: Type date, required
- direction: Type text, required, Notes AIRPORT_TO_HOTEL or HOTEL_TO_AIRPORT
- scheduled_flight_time: Type timestamptz, required
- booked_pickup_time: Type timestamptz, required, Notes Copied from the file. Never updated. The stale rebuild starts here.
- pickup_time: Type timestamptz, required, Notes Live pickup. Starts equal to booked_pickup_time.
- manual_override: Type boolean, required, Notes Immutable after load.
- cancelled: Type boolean, required, Notes Starts false.
- market, airport, hotel: Type text, optional, Notes Stored, unused.
- crew_count: Type integer, optional, Notes Stored, unused.

The migration doesn't add an index on flight_number and flight_date. The primary key on trip_id is the only index on this table. This build doesn't add any other index.

### flights

There is 1 row for each flight number and flight date that has at least 1 matching trip and at least 1 accepted or ignored message. A flight that doesn't match any trip doesn't get a row.

- flight_number: Type text
- flight_date: Type date
- watermark: Type timestamptz, optional, Notes Null until the first message for this flight is applied.

Primary key (flight_number, flight_date).

### flight_messages

Every well-formed message, including duplicates that we refuse, is identified by update_id. The row is inserted for the first delivery only.

- update_id: Type text, primary key, Notes Idempotency key.
- flight_number: Type text, required
- flight_date: Type date, required
- status: Type text, required, Notes SCHEDULED, DELAYED, CANCELLED
- scheduled_departure: Type timestamptz, optional
- scheduled_arrival: Type timestamptz, optional
- estimated_departure: Type timestamptz, optional
- estimated_arrival: Type timestamptz, optional
- source_timestamp: Type timestamptz, required
- received_order: Type bigint, identity, Notes Arrival order. Assigned on insert.
- outcome: Type text, required, Notes applied, ignored_older, or no_matching_trip

The migration doesn't add an index on flight_number, flight_date, and received_order. received_order is an identity column that records arrival order. The primary key on update_id is the only index on this table.

A duplicate delivery doesn't insert a second row. The unique primary key makes a retry safe.

### trip_history

- id: Type bigint, identity, primary key, Notes Recording order.
- trip_id: Type text, required, Notes The id of the trip. The migration doesn't add a foreign key.
- update_id: Type text, required, Notes The message that caused the entry. The migration doesn't add a foreign key.
- at: Type timestamptz, required, Notes The message source time.
- change: Type text, required, Notes pickupTime, cancelled, skipped
- from_value: Type text, required, Notes Instant formatted with a Z suffix, or true / false.
- to_value: Type text, required, Notes Same encoding.

The migration doesn't add an index on trip_id and id. The primary key on id is the only index on this table. A trip's history is read by trip_id and returned in id order.

GET /trips/{tripId} reads trips plus trip_history. It doesn't recompute. The webhook is responsible for keeping those rows equal to what Replay would produce for the messages received so far.

## 4. Accepting a message

POST /webhooks/flight-update calls one application service, AcceptFlightUpdate.

1. Validate the body. The body must include the required fields. Dates and instants must parse. status must be SCHEDULED, DELAYED, or CANCELLED. For SCHEDULED and DELAYED, both estimated times are present. On failure return 400 and don't write anything.
2. Open a transaction.
3. If update_id already exists, don't commit any change and return 200.
4. If the flight number and flight date don't match any trip, insert the message with outcome no_matching_trip and return 200. Don't create a flight row, and don't set a watermark.
5. Insert the flight row if it is missing, then lock that row for the rest of the transaction so a second message for the same flight waits.
6. Load the trips for that flight.
7. Call Apply.
8. Insert the message with outcome applied or ignored_older. When the outcome is ignored_older, leave trips, history, and the watermark as they were.
9. When the outcome is applied, update the watermark, update each changed trip, and insert the history rows.
10. Commit and return 200.

The response body is empty. Callers use the GET endpoints.

Two deliveries of the same update_id at the same moment: the primary key lets one insert win. The other gets a unique violation, which the service treats as a duplicate and answers 200. The loser's transaction doesn't store anything.

Two different messages for the same flight: the second waits on the flight row lock and then sees the watermark that the first one committed.

Validation stays outside the transaction. A malformed body with a brand-new id mustn't occupy that id, so a corrected retry can still be processed.

## 5. HTTP

JSON is camelCase. Instants are UTC with a Z suffix and whole seconds, matching the files (2027-01-14T18:25:00Z). Flight dates are YYYY-MM-DD. Booleans in history from / to are JSON booleans. They aren't strings. The text columns store true and false and the API parses them back.

- POST /webhooks/flight-update: Success 200, Failure 400 malformed
- GET /trips/{tripId}: Success 200 with the body in specification section 9.2, Failure 404 unknown id
- GET /trips/stale?asOf=: Success 200, trips sorted by tripId, Failure 400 missing or unparseable asOf

GET /trips/stale loads every trip's booked pickup and manual flag, loads every message ordered by received_order, and calls FindStale. The live pickup_time column isn't an input. pickupTime in the response is the rebuilt as-of pickup. reason is no_update or update_older_than_6_hours.

Those 3 routes are the API. Swagger is published at /swagger, and the browser page is served at /. There isn't a health route. Docker Compose waits until Postgres accepts connections.

## 6. Startup seed and FlightFeed

On API startup, if trips is empty, read assignment/trips.json and insert the 50 rows inside one transaction. booked_pickup_time and pickup_time are both set from pickupTime. cancelled is false. If any trip already exists, skip the load. The service doesn't reload or reset trips after messages have arrived.

Paths come from configuration. The supplied files live in assignment/:

```json
{
  "Data": {
    "TripsPath": "assignment/trips.json"
  },
  "ConnectionStrings": {
    "Postgres": "Host=localhost;Port=5432;Database=crewpickup;Username=crewpickup;Password=crewpickup"
  }
}
```

CrewPickup.FlightFeed reads assignment/flight_updates.json as a JSON array and POSTs each element to {BaseUrl}/webhooks/flight-update in index order. It doesn't sort. Any status other than 200 stops the program with a non-zero exit code. Default base URL is http://localhost:8080. Arguments are the base URL, then the updates path. Otherwise the environment variables FLIGHTFEED_BASE_URL and FLIGHTFEED_UPDATES_PATH are used.

Running the script a second time sends the same ids again. Each one hits the primary key and doesn't change anything.

## 7. Docker

docker-compose.yml runs PostgreSQL 16 and the API.

- Database crewpickup, user crewpickup, password crewpickup, port 5432.
- A volume keeps the data across restarts.
- The API image is built from the Dockerfile, listens on 8080, and waits until Postgres accepts connections.
- On a fresh volume the API applies the migration and seeds the trips.

FlightFeed stays on the host: dotnet run --project src/CrewPickup.FlightFeed.

## 8. Tests

Rule tests in CrewPickup.Tests call Replay and FindStale directly. They don't need Postgres. One test feeds the real trips.json and flight_updates.json through Replay and FindStale and asserts specification section 12: every pickup, the cancelled flag, the history counts, and the 18 stale rows at 2027-01-14T20:00:00Z.

The 5 cases that the brief names are small inputs. They aren't slices of the file:

- Duplicate: The application service, with an in-memory store, accepts the same message twice and keeps one history entry.
- Out of order: A newer delay, then an older delay with a different estimate. Pickup and history match the newer message only.
- Wrong day: Same flight number, different flightDate. The trip is unchanged.
- Manual override: Pickup unchanged, one skipped entry.
- Cancellation: Cancellation first, estimated times null, then an older delay. The trip is cancelled and the pickup stays where it was.

Two extra rule tests lock decisions that file order hides:

- Post the 5X419 delays before U0076. History records the pickup moving to the delay and then back to the booked time. The file itself produces an empty history for T1022, and the full-file test covers that.
- Two trips share a flight number and date. One applied message updates both. The supplied file never does this.

One API test boots the web application against PostgreSQL, using Testcontainers. It seeds an empty database, posts the file through the real webhook, and checks T1001, T1004, T1006, T1009, T1016, and the stale list. The in-memory full-file test already checks all 50 trips. This one checks that EF, the transaction, and the routes agree with the rules.

## 9. Trade-offs

The stale check reads the message log. The live pickup is the wrong input once FlightFeed has stored messages from after 20:00. Replay runs at most 190 messages in memory, and that is the whole cost. A later production version can keep hourly snapshots if this table grows. This exercise doesn't need them.

The webhook updates the watermark and the trip rows in place. That fits 1 message at a time. Tests of the file call Replay from the booked trips, so a drift between Apply and the stored rows shows up in the API test.

History records effects. Ignored messages and duplicates stay in flight_messages and stay out of trip_history. Dispatch reads the history. The message table is the feed log that makes idempotency and the 20:00 rebuild possible.

History values are text. 1 from_value / to_value pair covers an instant and a boolean. The API converts them back to JSON strings or booleans. A typed column per change would match the database more closely and would add tables that this exercise doesn't need.

The brief proves the rules by posting the file in order. The flight-row lock and the update_id primary key stop a double delivery, or 2 overlapping messages, from advancing the watermark twice. This design doesn't include a queue or a second instance.

## 10. Notes for a 24/7 operation

These stay notes in the README. They aren't features of this build.

- Authenticate the webhook (shared HMAC or a private network) so a third party can't move pickups.
- Alert when a trip becomes cancelled, and when the stale count at the current time crosses a threshold that the dispatch desk sets.
- Retry a failed POST from the feed with the same updateId. The primary key already makes that safe. Park a message that keeps failing validation.
- Log updateId, flight, and outcome on every POST. Trace one pickup change back to one message.
- Run one active API instance against the flight lock, or introduce a per-flight queue before running many instances.
