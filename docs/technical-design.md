# CrewPickup: technical design

This design is for the service in the specification.

The stack is C# on ASP.NET Core, .NET 10, PostgreSQL 16, and Entity Framework Core. One database, one API process, and FlightFeed.

## 1. The rule engine

Pickup changes, history, and the stale check live in one library. That library doesn't use ASP.NET or Entity Framework, so the rules can be checked without the database. The API calls the library. The library has three operations.

Apply one message to one flight. The caller passes the flight's watermark and every trip that shares that flight number and flight date, with the pickup and cancellation stored so far. The library returns the new watermark, the changes to each trip, and the history entries to append. The caller has already rejected a malformed body and a duplicate update id.

Rebuild from the booked trips. Pickup starts as the time in the trips file, cancelled is false, and history is empty. Apply runs once per message, in the order given. When a message doesn't match any trip, the caller records the id and the library skips the message. A rebuild of the supplied file applies sections 5 and 6 of the specification in file order.

Find the stale trips at a given time. Keep the messages whose source time is at or before that time, in the order they arrived. Rebuild from that shorter list, then apply the stale rule. The rebuild starts from the booked pickup. It doesn't read the live pickup.

When one message both clears a cancellation and changes the pickup, the cancellation entry is recorded first.

History from and to values are instants for a pickup change and a skip, and true or false for cancelled.

## 2. Database

The database is PostgreSQL. Times are timestamptz. A timestamptz is a database time that includes the time zone. They are stored and read as UTC. Flight dates are date. Entity Framework Core owns the schema through one migration. Each table has its primary key. Don't add foreign keys.

### trips

One row per trip, loaded before any message.

- trip_id: text, primary key
- flight_number: text, required
- flight_date: date, required
- direction: text, required. AIRPORT_TO_HOTEL or HOTEL_TO_AIRPORT
- scheduled_flight_time: timestamptz, required
- booked_pickup_time: timestamptz, required. Copied from the file. Never updated. The stale rebuild starts here.
- pickup_time: timestamptz, required. The live pickup. Starts equal to booked_pickup_time.
- manual_override: boolean, required. Immutable after load.
- cancelled: boolean, required. Starts false.
- market, airport, hotel: text, optional. Stored because the file has them. The rules don't read them.
- crew_count: integer, optional. Stored for the same reason.

A trip row exists before any flight row. The flight number and date on the trip are the link. A foreign key to flights would reject the load, because those flight rows do not exist yet, and some trips never receive news.

### flights

One row for each flight number and flight date that has at least one matching trip and at least one accepted or ignored message. A flight that doesn't match any trip doesn't get a row.

- flight_number: text
- flight_date: date
- watermark: timestamptz, optional. Empty until the first message for this flight is applied.

Primary key (flight_number, flight_date).

### flight_messages

Every well-formed message is stored on its first delivery, including a message that doesn't match any trip. update_id is the key that makes a second delivery of the same message leave the stored data unchanged.

- update_id: text, primary key
- flight_number: text, required
- flight_date: date, required
- status: text, required. SCHEDULED, DELAYED, or CANCELLED
- scheduled_departure, scheduled_arrival, estimated_departure, estimated_arrival: timestamptz, optional
- source_timestamp: timestamptz, required
- received_order: bigint, identity. Arrival order, assigned on insert.
- outcome: text, required. applied, ignored_older, or no_matching_trip

A duplicate delivery doesn't insert a second row. The primary key makes a retry safe. A message that doesn't match any trip has to be storable without a flight row, so this table doesn't reference flights.

### trip_history

- id: bigint, identity, primary key. Recording order.
- trip_id: text, required. The trip.
- update_id: text, required. The message that caused the entry.
- at: timestamptz, required. The message source time.
- change: text, required. pickupTime, cancelled, or skipped
- from_value: text, required. An instant with a Z suffix, or true or false.
- to_value: text, required. The same encoding.

A trip's history is the rows for that trip, in the order they were recorded.

## 3. Accepting a message

POST /webhooks/flight-update is one application operation.

1. Validate the body. The required fields are present. Dates and instants parse. status is SCHEDULED, DELAYED, or CANCELLED. For SCHEDULED and DELAYED, both estimated times are present. On failure return 400 and don't write anything.
2. Open a transaction.
3. If update_id already exists, don't commit anything else and return 200.
4. If the flight number and flight date don't match any trip, insert the message with outcome no_matching_trip and return 200. Don't create a flight row, and don't set a watermark.
5. Insert the flight row if it is missing, then lock that row for the rest of the transaction so a second message for the same flight waits.
6. Load the trips for that flight.
7. Apply the message.
8. Insert the message with outcome applied or ignored_older. When the outcome is ignored_older, leave trips, history, and the watermark as they were.
9. When the outcome is applied, update the watermark, update each changed trip, and insert the history rows.
10. Commit and return 200.

After each applied message, the stored pickup, the cancellation flag, and the history match a rebuild of the messages received so far.

Two deliveries of the same update_id at the same moment: the primary key lets one insert win. The other insert is rejected because that update id is already stored as the primary key. The service treats that as a duplicate. It answers 200. The loser's transaction doesn't store anything.

Two different messages for the same flight: the second waits on the flight row lock and then sees the watermark that the first one committed.

Validation stays outside the transaction. A malformed body with a new id must not occupy that id, so a corrected retry can still be processed.

## 4. HTTP

JSON names use camelCase. Camel case puts a capital letter on each word after the first, as in pickupTime. Instants are UTC with a Z suffix and whole seconds, the same shape as the files (2027-01-14T18:25:00Z). Flight dates are YYYY-MM-DD. In history, from and to are JSON booleans when the change is cancelled, and strings when the change is a time.

Swagger is at /swagger.

### POST /webhooks/flight-update

The body is one message, with the message fields in section 5.

- Applied, duplicate, ignored as older, or the flight doesn't match a trip: 200
- Malformed body: 400, and the service doesn't store anything

The response body is empty. Callers, including FlightFeed, learn what happened from the GET routes. A second POST of the same message returns 200 and leaves every GET result unchanged.

### GET /trips/{tripId}

Unknown id: 404.

A 200 response has this body. pickupTime and cancelled are the values after every message received so far. history is the full list from specification section 7, oldest first.

```json
{
  "tripId": "T1004",
  "flightNumber": "WN3630",
  "flightDate": "2027-01-14",
  "direction": "HOTEL_TO_AIRPORT",
  "scheduledFlightTime": "2027-01-14T13:45:00Z",
  "pickupTime": "2027-01-14T12:30:00Z",
  "manualOverride": false,
  "cancelled": false,
  "history": [
    {
      "updateId": "U0014",
      "at": "2027-01-14T05:25:00Z",
      "change": "pickupTime",
      "from": "2027-01-14T12:15:00Z",
      "to": "2027-01-14T12:40:00Z"
    },
    {
      "updateId": "U0015",
      "at": "2027-01-14T06:17:00Z",
      "change": "pickupTime",
      "from": "2027-01-14T12:40:00Z",
      "to": "2027-01-14T12:30:00Z"
    }
  ]
}
```

The route reads the stored trip and its history. It doesn't recompute.

### GET /trips/stale?asOf=

Missing asOf, or an asOf that is not a UTC instant: 400.

A 200 response has this body. pickupTime is the pickup as of asOf. newestUpdateAt is the newest source time received by asOf, or null when that flight didn't have any message by asOf. reason is no_update or update_older_than_window. trips is sorted by tripId. An empty list is 200 with "trips": [].

```json
{
  "asOf": "2027-01-14T20:00:00Z",
  "trips": [
    {
      "tripId": "T1041",
      "flightNumber": "UA2686",
      "flightDate": "2027-01-15",
      "direction": "AIRPORT_TO_HOTEL",
      "pickupTime": "2027-01-15T17:15:00Z",
      "newestUpdateAt": null,
      "reason": "no_update"
    }
  ]
}
```

The route runs the stale operation from section 1.

## 5. Startup seed and FlightFeed

The supplied files use these JSON names.

A trip has tripId, flightNumber, flightDate, direction, scheduledFlightTime, pickupTime, and manualOverride. direction is AIRPORT_TO_HOTEL or HOTEL_TO_AIRPORT. The file also has market, airport, hotel, and crewCount. The load stores those four. The rules don't read them.

A message has updateId, flightNumber, flightDate, status, scheduledDeparture, scheduledArrival, estimatedDeparture, estimatedArrival, and sourceTimestamp. status is SCHEDULED, DELAYED, or CANCELLED. On a cancelled message the estimated times are null.

The stale check takes the instant as asOf.

The stale window is the setting Stale:WindowHours. This build uses 2. News that is exactly that old isn't stale. It has to be older. An environment variable can set the same value as Stale__WindowHours.

On API startup, if trips is empty, read the supplied trips file and insert the 50 rows inside one transaction. booked_pickup_time and pickup_time are both set from pickupTime. cancelled is false. If any trip already exists, skip the load.

Configuration supplies the trips path and the Postgres connection. For a local run the database is crewpickup on localhost port 5432, with user and password crewpickup.

FlightFeed reads that file as a JSON array. It posts each element to /webhooks/flight-update, from the first position in the array to the last. It doesn't sort. Any status other than 200 stops the program with a non-zero exit code. The default base URL is http://localhost:8080. The base URL and the updates path can be passed on the command line or by configuration.

Running FlightFeed a second time sends the same ids again. Each one hits the primary key and doesn't change anything.

## 6. Docker

Compose runs PostgreSQL 16 and the API.

- Database crewpickup, user crewpickup, password crewpickup, port 5432.
- A volume keeps the data across restarts.
- The API listens on 8080 and waits until Postgres accepts connections.
- On a fresh volume the API applies the migration and seeds the trips.

FlightFeed stays on the host. It is not part of the API image.

## 7. Tests

The rule checks call the rule engine. They don't need Postgres.

One check runs the supplied trips and the supplied updates through a full rebuild and the stale check, and it checks the file order in specification section 10.

The other rule checks use small inputs, rather than slices of the file.

File order hides two cases, so they need their own checks.

- For flight 5X419, the delays arrive before the later scheduled message. History records the pickup moving to the delay and then back to the booked time.
- Two trips share one flight number and date. One applied message updates both.

One check starts the API against a Postgres database that is created for the check and then thrown away. It loads the trips into that empty database, posts the file, and checks the worked examples and the stale list. That check is there so saving, the transaction, and the routes follow the same rules.

## 8. Trade-offs

The stale check reads the message log, because the live pickup is wrong once messages from after 20:00 have been stored. The supplied file has 190 distinct messages, so a rebuild fits in memory. A saved copy of the pickup at a given time can wait until the table is larger than this exercise.

The webhook updates the watermark and the trip rows in place, which fits one message at a time.

Dispatch reads the history. The message table is the log of the feed. A second delivery does nothing new, because that id is already in the log. The 20:00 check rebuilds from the same log.

History values are text. A typed column per change would match the database more closely and would add tables this exercise doesn't need.

## 9. Notes for a 24/7 operation

These are operating notes. They are not features of this build.

- Authenticate the webhook with a shared HMAC, or with a private network. HMAC is a code that is made with a shared secret. A third party then can't move pickups.
- Alert when a trip becomes cancelled, and when the stale count at the current time crosses a threshold the dispatch desk sets.
- Retry a failed POST from the feed with the same update id. The primary key already makes that safe. Park a message that keeps failing validation.
- Log the update id, the flight, and the outcome on every POST, so one pickup change can be traced to one message.
- Run one API instance against the flight lock, or introduce a queue per flight before running more than one instance.
