# CrewPickup — technical design

CrewPickup is the service specified in `docs/specification.md`. It keeps crew van pickup times lined up with flight news. This document says how that behavior is built. It does not add rules.

Stack: C# on ASP.NET Core, .NET 10, PostgreSQL 16, Entity Framework Core. One database, one API process, one replay console.

## 1. Solution shape

```
CrewPickup.sln
src/CrewPickup.Core/          rules, no ASP.NET, no EF
src/CrewPickup.Api/           HTTP, EF Core, startup seed
src/CrewPickup.Replay/        posts flight_updates.json in file order
tests/CrewPickup.Tests/       rule tests, plus one test through the API
docker-compose.yml
Dockerfile
trips.json
flight_updates.json
docs/specification.md
docs/technical-design.md
```

The rules live in `CrewPickup.Core` so the webhook, the stale check, and the tests call the same code. The API project is the only place that knows about HTTP and PostgreSQL. The replay project is a console that talks to the API over HTTP, the same way the feed would.

`market`, `airport`, `hotel`, and `crewCount` are stored on the trip row so the loader does not drop fields. No query and no rule reads them, and the HTTP responses leave them out.

## 2. The one rule engine

All pickup, history, and stale behavior goes through three methods in `CrewPickup.Core`:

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

`Apply` handles one new message for one flight. The snapshot carries the flight watermark and every trip with that flight number and flight date, including the pickup and cancellation flag currently stored. It returns the new watermark, the trip mutations, and the history entries to append. It assumes the caller has already rejected a malformed body and a duplicate `updateId`.

`Replay` starts from the booked trips (pickup from `trips.json`, `cancelled = false`, empty history) and calls `Apply` once per message, in the order given. Messages whose flight matches no trip are skipped inside `Replay` after the caller has recorded the id. This is how section 12 of the specification is produced, and it is the method the tests assert against the JSON files.

`FindStale` keeps only messages with `sourceTimestamp <= asOf`, preserves their arrival order, runs `Replay` on that shorter list, then applies the stale rule to the resulting pickups. It reads the booked pickup, not the live pickup column. A message produced after `asOf` can sit earlier in the file than an older message; leaving it out of this replay is what lets the older message count at 20:00.

`Apply` ignores a message when `sourceTimestamp < watermark`. An equal source time is applied. `SCHEDULED` and `DELAYED` share the formula. A manual trip gets a `skipped` history entry and keeps its pickup. A `CANCELLED` message records `cancelled` from `false` to `true` when the flag flips, and does not change the pickup. A later `SCHEDULED` or `DELAYED` message on a cancelled trip records `cancelled` from `true` to `false`, then a `pickupTime` entry when the formula returns a different instant. When one message writes two entries, the flag entry is first and the pickup or skip entry is second.

History `from` / `to` values are instants for `pickupTime` and `skipped`, and booleans for `cancelled`.

## 3. Database

PostgreSQL. Times are `timestamptz`, stored and read as UTC. Flight dates are `date`. Entity Framework Core owns the schema through one migration.

### `trips`

| Column | Type | Notes |
|---|---|---|
| `trip_id` | text, primary key | |
| `flight_number` | text, not null | |
| `flight_date` | date, not null | |
| `direction` | text, not null | `AIRPORT_TO_HOTEL` or `HOTEL_TO_AIRPORT` |
| `scheduled_flight_time` | timestamptz, not null | |
| `booked_pickup_time` | timestamptz, not null | Copied from the file. Never updated. The stale rebuild starts here. |
| `pickup_time` | timestamptz, not null | Live pickup. Starts equal to `booked_pickup_time`. |
| `manual_override` | boolean, not null | Immutable after load. |
| `cancelled` | boolean, not null | Starts false. |
| `market`, `airport`, `hotel` | text, null | Stored, unused. |
| `crew_count` | integer, null | Stored, unused. |

Index on `(flight_number, flight_date)`.

### `flights`

One row per flight number + flight date that has at least one matching trip and at least one accepted or ignored message. Unknown flights (no trip) do not get a row.

| Column | Type | Notes |
|---|---|---|
| `flight_number` | text | |
| `flight_date` | date | |
| `watermark` | timestamptz, null | Null until the first message for this flight is applied. |

Primary key `(flight_number, flight_date)`.

### `flight_messages`

Every well-formed message, including duplicates that we refuse, is identified by `update_id`. The row is inserted for the first delivery only.

| Column | Type | Notes |
|---|---|---|
| `update_id` | text, primary key | Idempotency key. |
| `flight_number` | text, not null | |
| `flight_date` | date, not null | |
| `status` | text, not null | `SCHEDULED`, `DELAYED`, `CANCELLED` |
| `scheduled_departure` | timestamptz, null | |
| `scheduled_arrival` | timestamptz, null | |
| `estimated_departure` | timestamptz, null | |
| `estimated_arrival` | timestamptz, null | |
| `source_timestamp` | timestamptz, not null | |
| `received_order` | bigint, identity | Arrival order. Assigned on insert. |
| `outcome` | text, not null | `applied`, `ignored_older`, or `no_matching_trip` |

Index on `(flight_number, flight_date, received_order)`.

A duplicate delivery does not insert a second row. The unique primary key is what makes a retry safe.

### `trip_history`

| Column | Type | Notes |
|---|---|---|
| `id` | bigint, identity, primary key | Recording order. |
| `trip_id` | text, not null, references `trips` | |
| `update_id` | text, not null, references `flight_messages` | |
| `at` | timestamptz, not null | The message source time. |
| `change` | text, not null | `pickupTime`, `cancelled`, `skipped` |
| `from_value` | text, not null | Instant formatted with a `Z` suffix, or `true` / `false`. |
| `to_value` | text, not null | Same encoding. |

Index on `(trip_id, id)`.

`GET /trips/{tripId}` reads `trips` plus `trip_history`. It does not recompute. The webhook is responsible for keeping those rows equal to what `Replay` would produce for the messages received so far.

## 4. Accepting a message

`POST /webhooks/flight-update` calls one application service, `AcceptFlightUpdate`.

1. Validate the body. Required fields present, dates and instants parse, `status` is one of the three values. For `SCHEDULED` and `DELAYED`, both estimated times are present. On failure return `400` and write nothing.
2. Open a transaction.
3. If `update_id` already exists, commit nothing and return `200`.
4. If no trip has that flight number and flight date, insert the message with outcome `no_matching_trip` and return `200`. No flight row, no watermark.
5. Insert the flight row if it is missing, then lock it with `SELECT … FOR UPDATE`.
6. Load the trips for that flight.
7. Call `Apply`.
8. Insert the message with outcome `applied` or `ignored_older`. When the outcome is `ignored_older`, leave trips, history, and the watermark as they were.
9. When the outcome is `applied`, update the watermark, update each changed trip, and insert the history rows.
10. Commit and return `200`.

The response body is empty. Callers use the GET endpoints.

Two deliveries of the same `update_id` at the same moment: the primary key lets one insert win. The other gets a unique violation, which the service treats as a duplicate and answers `200`. The loser's transaction stores nothing.

Two different messages for the same flight: the second waits on the flight row lock and then sees the watermark the first one committed.

Validation stays outside the transaction. A malformed body with a brand-new id must not occupy that id, so a corrected retry can still be processed.

## 5. HTTP

JSON is camelCase. Instants are UTC with a `Z` suffix and whole seconds, matching the files (`2027-01-14T18:25:00Z`). Flight dates are `YYYY-MM-DD`. Booleans in history `from` / `to` are JSON booleans, not strings. The text columns store `true` and `false` and the API parses them back.

| Route | Success | Failure |
|---|---|---|
| `POST /webhooks/flight-update` | `200` | `400` malformed |
| `GET /trips/{tripId}` | `200` with the body in specification section 9.2 | `404` unknown id |
| `GET /trips/stale?asOf=` | `200`, trips sorted by `tripId` | `400` missing or unparseable `asOf` |

`GET /trips/stale` loads every trip's booked pickup and manual flag, loads every message ordered by `received_order`, and calls `FindStale`. The live `pickup_time` column is not an input. `pickupTime` in the response is the rebuilt as-of pickup. `reason` is `no_update` or `update_older_than_6_hours`.

Development turns on the OpenAPI document so the walkthrough can see the three routes. `/health` returns `200` once the process is up, for Docker Compose.

## 6. Startup seed and replay

On API startup, if `trips` is empty, read `trips.json` and insert the 50 rows inside one transaction. `booked_pickup_time` and `pickup_time` are both set from `pickupTime`. `cancelled` is false. If any trip already exists, skip the load. The service does not reload or reset trips after messages have arrived.

Paths come from configuration, defaulting to `trips.json` and `flight_updates.json` at the repository root:

```json
{
  "Data": {
    "TripsPath": "trips.json"
  },
  "ConnectionStrings": {
    "Postgres": "Host=localhost;Port=5432;Database=crewpickup;Username=crewpickup;Password=crewpickup"
  }
}
```

`CrewPickup.Replay` reads `flight_updates.json` as a JSON array and POSTs each element to `{BaseUrl}/webhooks/flight-update` in index order. It does not sort. Any status other than `200` stops the script with a non-zero exit code. Default base URL is `http://localhost:8080`.

Running the script a second time sends the same ids again. Each one hits the primary key and changes nothing.

## 7. Docker

`docker-compose.yml` runs PostgreSQL 16 and the API.

- Database `crewpickup`, user `crewpickup`, password `crewpickup`, port `5432`.
- A volume keeps the data across restarts.
- The API image is built from the Dockerfile, listens on `8080`, and waits until Postgres accepts connections.
- On a fresh volume the API applies the migration and seeds the trips.

The replay stays on the host: `dotnet run --project src/CrewPickup.Replay`.

## 8. Tests

Rule tests in `CrewPickup.Tests` call `Replay` and `FindStale` directly. They do not need Postgres. One test feeds the real `trips.json` and `flight_updates.json` through `Replay` and `FindStale` and asserts specification section 12: every pickup, the cancelled flag, the history counts, and the 18 stale rows at `2027-01-14T20:00:00Z`.

The five cases the brief names are small inputs, not slices of the file:

| Test | Asserts |
|---|---|
| Duplicate | The application service, with an in-memory store, accepts the same message twice and keeps one history entry. |
| Out of order | A newer delay, then an older delay with a different estimate. Pickup and history match the newer message only. |
| Wrong day | Same flight number, different `flightDate`. The trip is unchanged. |
| Manual override | Pickup unchanged, one `skipped` entry. |
| Cancellation | Cancellation first, estimated times null, then an older delay. The trip is cancelled and the pickup stays where it was. |

Two extra rule tests lock decisions that the file-order replay hides:

- Post the `5X419` delays before `U0076`. History shows the pickup move out and back to the booked time. The file itself produces an empty history for T1022, and the full-file test covers that.
- Two trips share a flight number and date. One applied message updates both. The supplied file never does this.

One API test boots the web application against PostgreSQL (Testcontainers), seeds an empty database, posts the file through the real webhook, and checks T1001, T1004, T1006, T1009, T1016, and the stale list. The in-memory full-file test already checks all 50 trips. This one checks that EF, the transaction, and the routes agree with the rules.

## 9. Trade-offs

**Recompute stale from the log.** The live pickup column is the wrong input once the replay has stored messages from after 20:00. Replaying at most 190 messages in memory is the whole cost. A later production version can keep hourly snapshots if this table grows. The exercise does not need them.

**Incremental webhook, full replay in tests.** The webhook updates the watermark and the trip rows in place, which is the right shape for one message at a time. Tests of the file call `Replay` from the booked trips, so a drift between `Apply` and the stored projection shows up in the API test.

**History stores effects.** Ignored messages and duplicates stay in `flight_messages` and stay out of `trip_history`. Dispatch reads the history. The message table is the feed log that makes idempotency and the 20:00 rebuild possible.

**Text for history values.** One `from_value` / `to_value` pair covers an instant and a boolean. The API converts them back to JSON strings or booleans. A typed column per change would match the database more closely and would add tables the walkthrough does not need.

**Single writer assumed, lock included.** The brief's proof is a sequential replay. The flight-row lock and the `update_id` primary key are there so a double delivery or two overlapping messages cannot advance the watermark twice. There is no queue and no second instance in this design.

## 10. What the README will say about a 24/7 operation

These stay notes in the README. They are not features of this build.

- Authenticate the webhook (shared HMAC or a private network) so a third party cannot move pickups.
- Alert when a trip becomes cancelled, and when the stale count at "now" crosses a threshold the dispatch desk agrees.
- Retry a failed POST from the feed with the same `updateId`. The primary key already makes that safe. Park a message that keeps failing validation.
- Log `updateId`, flight, and outcome on every POST. Trace one pickup change back to one message.
- Run one active API instance against the flight lock, or introduce a per-flight queue before running many instances.
