**CrewPickup**
*Sample PoC to move a crew van pickup when a newer flight message arrives*

This is a summary overview about the project.
Detailed specs were gathered under docs/specification.md

A sample UI is currently deployed at:
- http://69.197.174.151:8080
- http://69.197.174.151:8080/swagger

Examples

The screenshots below come from the sample UI.
Idempotency is fully ensured, so feel free to click & execute everything: operations will not be moving the pickups again

Example 1 (a stored delay): 

- The page reads the booked trip T1001 after the (related) flight message U0004 is already stored
- Pickup is 18:25, and our history table does have this row
- Before the flight message U0004, the pickup is the booked time (18:05), and the history is empty
- The screenshot shows the stored message. ![Open T1001](docs/screenshots/example-01-open-trip.png)

Example 2 (the same delay again): 

- Posting U0004 again leaves the pickup at 18:25 & history doesn't grow
- Arrival 18:10 sets the pickup to 18:25 only the first time that message is stored
![Delay U0004](docs/screenshots/example-02-delay.png)

Example 3 (an older message):

- The page posts a flight update message (U0001) which is older (saying flight is on time)
- Its source time is 02:27, and since it's older than U0004,
- the pickup stays 18:25 & the history doesn't grow
![Older U0001](docs/screenshots/example-03-older.png)

Example 4 (a manual trip):

- Posting U0025 (a flight delay) leaves the trip T1006 at 18:20 (because that's a manual trip)
- The skip (i.e., a history row marked as "skipped") was already stored, so history doesn't grow
- Without this, the departure at 20:25 - 90 min would have set it to 18:55
![Manual T1006](docs/screenshots/example-04-manual.png)

Example 5 (a cancellation):

- Cancelled flight message U0055 leaves the related pickup (T1016) at 18:00
- The trip T1016 is marked cancelled and a new row is added to history (change: cancelled - false to true)
![Cancel T1016](docs/screenshots/example-05-cancel.png)

Example 6 (a wrong day):

- The flight update U0187 is posted
- That message is about the flight DL1479 on 13 Jan
- However, the trip T1009 is that same flight number but on 14 Jan (the same flight number on 2 dates counts as 2 flights)
- Pickup stays 19:00 and history stays empty
![Wrong day T1009](docs/screenshots/example-06-wrong-day.png)

Example 7 (stale trips):

- The page asks for trips that are stale at 14 Jan 2027, 20:00 UTC
- As of that date, there are 24 trips (and as of latest, there are 22 because 2 have received news in the meantime)  
![Stale at 20:00](docs/screenshots/example-07-stale.png)

In order to depoy it locally on [http://localhost:8080](http://localhost:8080) please run:

- For spinning up PostgreSQL 16 on port 5432 with credentials crewpickup/crewpickup:
docker compose up --build (spins up PostgreSQL 16 on port 5432 with credentials crewpickup/crewpickup)
- For running the API: 
dotnet run --project src/CrewPickup.Api
- For populating the DB, this will post each object in assignment/flight_updates.json, keeping the order of the file:
dotnet run --project src/CrewPickup.FlightFeed
- Run the tests with dotnet test.

The API has 3 routes:

- POST /webhooks/flight-update (stores a flight message)
- GET /trips/{tripId} (returns a trip)
- GET /trips/stale?asOf={timestamp} (lists trips that are stale at that time)

How it was built

- starting point documentation: assignment/TAKE_HOME.md
- before coding, the main requirements were all extracted and detailed under docs/specification.md
- and an architectural documentation was put into place: docs/technical-design.md 
- the specifications say what rules to build and the design document says how to build those rules
- the code follows that design

High level:

- A basic web app, split into a rules library and a program to host it
- Simple approach: CrewPickup.Core & CrewPickup.Api
- CrewPickup.Core
  - contains the pickup rules
  - contains the various types
  - no reference to ASP.NET or Entity Framework
- CrewPickup.Api
  - references CrewPickup.Core
  - talks to PostgreSQL
  - serves the 3 routes, the index page, and Swagger
  - the index page is a very small Angular build (under wwwroot), just to have a basic UI with samples
- History: a ledger containing each trip info (an "effect" that was applied for each trip)
- Watermark: a field on the Flights table holding the time of the latest news
- Pickup & Booked pickup times: fields indicating the original immutable pickups (from assignment/trips.json) vs the actual recalculated pickup time
- TODO:
  - A prod-ready architecture would imply a better separation of concerns:
    - a true domain driven design
    - a separate DB project, hosted page, controllers & DTOs
    - strict methods with single responsibilities
    - DB normalization
    - foresee multiple message sources

Classes

- FlightRules
  - decides what a flight message does to a pickup
  - 2 main methods: 
    - Apply: takes the flight and a message, applies the message and returns the new details
    - FindStale: which trips still need a van after a specified time, and whose flight news is missing or old (a Replay in memory is performed)
- FlightUpdateService
  - contains AcceptAsync() which applies the flight rules (calls FlightRules class) for a message that matches a trip
  - it's the live path for messages
  - keeps the history rows (EfCrewPickupStore writes the pickup changes to history)

Database

- 4 tables
  - trips: one row per trip
  - flight_messages: every message that the API accepts
  - update_id: the idempotency key that the caller generates (PK, sent on each message)
  - trip_history: a ledger for what a message did to a trip.
  - the DB generates trip_history.id and flight_messages.received_order
  - for simplicity, not enforcing links between the tables (or else messages may be rejected)

```mermaid
erDiagram
    trips {
        trip_id text PK
        flight_number text
        flight_date date
        booked_pickup_time timestamptz
        pickup_time timestamptz
        manual_override boolean
        cancelled boolean
    }
    flights {
        flight_number text PK
        flight_date date PK
        watermark timestamptz
    }
    flight_messages {
        update_id text PK
        flight_number text
        flight_date date
        source_timestamp timestamptz
        received_order bigint
        outcome text
    }
    trip_history {
        id bigint PK
        trip_id text
        update_id text
        at timestamptz
        change text
        from_value text
        to_value text
    }
```



Some misc decisions:

- Rules sit in CrewPickup.Core
- The API stores the rows
- The page and the API document are extra & for presentation purposes
- FlightFeed is the program that posts assignment/flight_updates.json in file order
---
- The stale window is 2 hours, set by Stale:WindowHours
- A stale check starts from the booked pickup
- It considers only messages that have a source time before the check time
- It applies those messages in the order that they arrived
---
- When 2 messages arrive for 1 flight, the API locks that flight
- The 2nd message will wait until the first one finished
- This is done via a DB transaction (mock update) - see LockFlightAsync

Filling the database

- On startup the API creates the tables
- When trips table is empty it loads assignment/trips.json (with Cancelled = false by default).
- FlightFeed posts each object to POST /webhooks/flight-update (in the order of the file)
- A status other than 200 stops it

Potential improvements:

- Secure the endpoints, especially the messages webhook
- Alert when a trip is cancelled (subscribers/events)
- Alert when the stale count crosses a threshold set by the admin
- Retry a failed POST with the same update_id (also park a message that keeps failing checks - DLQ)
- Log the update_id, the flight, and the outcome on every POST
- Adapt for multiple API instances (e.g. add a message queue per flight)

