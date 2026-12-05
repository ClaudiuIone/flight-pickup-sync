# 654 Global – Take-Home Project: Flight-to-Pickup Sync Service

**Time box:** about 4 hours. Don't go far past that; an honest note on what you'd do next is worth more than extra features.
**Due:** within 5 days of receiving this.
**Deliver:** a link to a GitHub repo (public, or private with access granted to us).

## Background

654 Global moves airline crews between airports and hotels. Pickup times depend on live flight times: when a flight is delayed, the crew's pickup has to move with it. Flight status updates arrive from an outside feed, and that feed is messy: updates repeat, arrive out of order, and sometimes describe the same flight number on a different day.

Your job is to build a small service that keeps pickup times correct as flight updates arrive.

All data in this project is fictional.

## What's included

- **trips.json:** 50 crew trips. Each has a `tripId`, `flightNumber`, `flightDate`, `direction` (`AIRPORT_TO_HOTEL` or `HOTEL_TO_AIRPORT`), `scheduledFlightTime`, `pickupTime` and a `manualOverride` flag.
- **flight_updates.json:** 212 flight status updates. Each has an `updateId`, `flightNumber`, `flightDate`, `status` (`SCHEDULED`, `DELAYED` or `CANCELLED`), scheduled and estimated departure and arrival times, and a `sourceTimestamp` (when the feed produced the update).

All times are UTC.

## What to build

Use **C#/.NET or TypeScript/Node**, your choice, with **PostgreSQL**.

1. **Load the trips** into the database.
2. **`POST /webhooks/flight-update`** accepts one update. Calling it twice with the same update must be safe.
3. **`GET /trips/{tripId}`** returns the trip with its current pickup time and the history of every change: what changed, from what, to what, when, and which update caused it.
4. **`GET /trips/stale?asOf={timestamp}`** returns trips that need a dispatcher's attention (see the stale rule below).
5. **A replay script** that sends every update in `flight_updates.json` to the webhook, in the order they appear in the file.

### Pickup rules

- **Airport → hotel:** pickup = estimated arrival + 15 minutes.
- **Hotel → airport:** pickup = estimated departure − 90 minutes.
- An update applies only to trips with the **same flight number and flight date**.
- **Ignore an update older** (by `sourceTimestamp`) than the newest one already applied to that flight.
- **Manual override:** if a trip has `manualOverride: true`, never change its pickup time, but record that an update was skipped.
- **Cancelled flight:** don't change the pickup time; mark the trip so dispatch can see it.

### Stale rule

As of a given time, a trip is **stale** if its pickup is after that time and **either** its flight has no updates received at or before that time, **or** the newest such update is more than 6 hours old. When you run the replay, check the result with `asOf=2027-01-14T20:00:00Z`.

## Also include

- **A schema or migration** for PostgreSQL.
- **Tests** covering at least: duplicate updates, out-of-order updates, wrong-day flights, manual overrides and cancellations.
- **A one-page README:**
  - how to run it (Docker Compose is welcome but not required);
  - the decisions and trade-offs you made;
  - what you'd add before running this 24/7 in production, such as monitoring, alerting, retries and security.

## What we look at

- Correct handling of the messy cases above.
- A clear audit trail of every pickup change.
- Readable, well-organised code sized for a 4-hour job. No need for microservices or Kubernetes.
- Tests that prove the edge cases.
- A README that shows how you'd run this for a 24/7 operation.

## Next step

Once you send the repo, we'll set up a 30-minute call where you walk us through your code and decisions.

Questions are welcome at any time. Reply to the email this came with.
