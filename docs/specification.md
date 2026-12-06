# CrewPickup: specification

CrewPickup stores a pickup time for each crew trip and moves that time when newer flight news arrives.

The source brief is assignment/TAKE_HOME.md. The supplied files are assignment/trips.json (50 trips) and assignment/flight_updates.json (212 messages). All times in those files, and in this service, are UTC.

## 1. The situation

654 Global drives airline crews between airports and hotels. Each drive is a trip. Each trip has a pickup time: when the van collects the crew.

That time depends on the flight.

- Airport to hotel. The crew is on the inbound flight. The van collects them after landing. Pickup = estimated arrival + 15 minutes.
- Hotel to airport. The crew is at the hotel. The van must deliver them before departure. Pickup = estimated departure minus 90 minutes.

An outside system watches flights and produces a message each time it has news: still on schedule, delayed, or cancelled. That stream of messages is the feed.

In this exercise the outside system isn't live. flight_updates.json is a recording of the feed. FlightFeed is the program that reads that file from top to bottom and hands each message to the service, in that order, as if the news were just arriving.

## 2. What the service does

1. Load the 50 trips into PostgreSQL before any message is processed.
2. Accept one flight message at a time on POST /webhooks/flight-update.
3. Keep each trip's pickup time correct as messages arrive, and keep a history of every change.
4. Return one trip, including that history, on GET /trips/{tripId}.
5. Return the trips that a dispatcher should look at on GET /trips/stale?asOf={timestamp}.
6. Provide FlightFeed, which posts every message in file order.

This exercise doesn't include a screen, a login, or any other API.

## 3. Words

- Trip: One van job. Identified by tripId.
- Flight: One flight on one date. Identified by flightNumber + flightDate together. OO3245 on 14 January and OO3245 on 15 January are two flights.
- Message: One object from the feed. Identified by updateId.
- Source time: The message's sourceTimestamp: when the feed produced that news. This isn't the time that our server happened to receive the HTTP call.
- Applied: The service accepted the message as the newest news for that flight and advanced that flight's watermark to its source time.
- Watermark: The newest source time already applied to a flight.
- Pickup: The current van time stored on the trip.
- History: The ordered list of changes and recorded skips for one trip.
- FlightFeed: The console that posts flight_updates.json to the webhook in file order.

market, airport, hotel, and crewCount are present on trips and aren't used by any rule. The loader must accept them.

## 4. Data the service starts from

### 4.1 A trip

From trips.json:

- tripId: Stable id, such as T1001.
- flightNumber: Such as OO3245.
- flightDate: Calendar date of the flight, YYYY-MM-DD.
- direction: AIRPORT_TO_HOTEL or HOTEL_TO_AIRPORT.
- scheduledFlightTime: The original arrival (airport to hotel) or original departure (hotel to airport).
- pickupTime: The van time booked before any message.
- manualOverride: When true, messages mustn't change pickupTime.

After loading, and before any message:

- All 50 trips exist.
- pickupTime and manualOverride match the file.
- Cancelled is false on every trip.
- Every history is empty.

The 45 trips with manualOverride: false already satisfy the pickup formula against scheduledFlightTime. The other 5 trips are manual, and each pickup is 20 minutes earlier than that formula. Those pickups must still be the file values: T1006 18:20, T1013 15:45, T1020 16:35, T1037 08:40, T1045 16:45, on the dates in the file.

Loading trips again after messages have been processed is out of scope. FlightFeed runs against a database that was loaded once and has then only been changed by the webhook.

### 4.2 A message

From flight_updates.json:

- updateId: Stable id, such as U0004. The idempotency key.
- flightNumber: Flight number this news is about.
- flightDate: Flight date this news is about.
- status: SCHEDULED, DELAYED, or CANCELLED.
- scheduledDeparture, scheduledArrival: Timetable times. The pickup formula doesn't use them.
- estimatedDeparture, estimatedArrival: The times that the pickup formula uses. Both are null on the cancelled message.
- sourceTimestamp: When the feed produced this news.

The file contains 212 objects and 190 distinct updateId values. The 22 repeats are the same id and the same body, appearing later in the file.

## 5. Accepting one message

Process each message on its own, in the order that it arrives. Don't sort the feed first. The result of the supplied file is defined by file order plus the rules below.

For one message, in this order:

1. Malformed. If a required field is missing, a timestamp or date doesn't parse, or status isn't one of the three values, reject the message. Don't store it. The supplied file doesn't contain a message like that.
2. Duplicate. If this updateId was already received, stop. Don't change any trip, watermark, or history. A second delivery is a success. It isn't an error. The first stored body wins even if a later delivery with the same id carried different fields.
3. Remember the id. Store the message so a later duplicate can be recognized, including when the next steps ignore it or don't match any trip.
4. The flight isn't among the trips. flightNumber and flightDate together match zero trips. Stop after storing the id. This includes every message dated 2027-01-13. Those messages mustn't change a trip on another date that happens to reuse the flight number.
5. Older news. The flight already has a watermark, and this message's source time is strictly earlier than that watermark. Stop. Don't change pickups, cancellation, or history.
6. Apply. Set the flight watermark to this message's source time. Then apply the message to every matching trip, as in section 6.

A source time equal to the watermark isn't older. It is applied. The supplied file never has two different ids with the same source time on the same flight. The only equal times are duplicate ids, and step 2 already stopped those.

SCHEDULED and DELAYED use the same pickup formula. A SCHEDULED message can move a pickup back to the timetable time after an earlier delay.

## 6. Applying a message to a trip

A message applies separately to each trip with that flightNumber and flightDate. The supplied file has one trip per flight. The service must still update every match if there is more than one.

### 6.1 Pickup formula

For SCHEDULED and DELAYED:

- AIRPORT_TO_HOTEL: pickup = estimatedArrival + 15 minutes.
- HOTEL_TO_AIRPORT: pickup = estimatedDeparture minus 90 minutes.

Both estimated times are required for those two statuses. If either is missing, reject the message as malformed (section 5 step 1) before any watermark moves.

The new pickup replaces the stored pickup. It isn't added onto the previous pickup. A later message may name an earlier estimated time than an older message. The van moves earlier when that later message is the one that gets applied.

### 6.2 Manual override

If manualOverride is true, the pickup value doesn't change.

If this message was applied (it passed section 5 and moved the watermark), record one history entry: the update was skipped because of the manual override. from and to are both the pickup that was left in place.

An older message that stopped at section 5 step 5 isn't a skip. It doesn't produce a history entry.

A manual trip can still be marked cancelled by section 6.3. The supplied file doesn't contain a cancellation that matches a manual trip.

### 6.3 Cancellation

A CANCELLED message doesn't change the pickup. Its estimated times are null and mustn't be fed to the formula.

When the trip isn't already cancelled, mark it cancelled and record that change (false to true). When it is already cancelled, don't record another change for the flag.

The pickup left in place is whatever the trip held when this cancellation was applied. Older delay messages that arrive afterwards are ignored because they are behind the watermark. They mustn't move the pickup after the cancellation has been applied.

### 6.4 A later message that isn't a cancellation

If a SCHEDULED or DELAYED message is applied to a trip that is currently cancelled, clear the cancellation (true to false) and then run the pickup formula, including the manual-override rule. The supplied file never does this.

### 6.5 When the pickup value doesn't change

If the formula produces the same instant that the trip already has, don't write a pickup history entry. The watermark still moves, and a manual trip still gets its skip entry.

## 7. History

GET /trips/{tripId} returns every recorded change, oldest first, in the order that they were recorded.

Each entry has:

- updateId: The message that caused it.
- at: That message's sourceTimestamp.
- change: pickupTime, cancelled, or skipped.
- from: Previous value.
- to: New value. For skipped, from and to are the same pickup time.

One applied message may record more than one entry on the same trip. Clearing a cancellation and changing the pickup are two entries with the same updateId.

The history stays as it was in these cases.

- The original pickup loaded from trips.json doesn't create an entry.
- A duplicate updateId doesn't create an entry.
- A message ignored as older doesn't create an entry.
- A message for a different flight date doesn't create an entry.
- An applied SCHEDULED or DELAYED message doesn't create a pickup entry when the formula returns the pickup already stored.

## 8. Stale trips

GET /trips/stale?asOf={timestamp} returns the trips that are stale at that instant. asOf is an instant. It isn't the clock time on the machine that runs FlightFeed.

Received by asOf means a stored message for that same flight (flightNumber + flightDate) that has a sourceTimestamp less than or equal to asOf. Wall-clock time of the HTTP request isn't used. Messages produced after 20:00 stay out of the check for asOf=2027-01-14T20:00:00Z, even after the whole file has been posted. Messages produced after 20:00 count as unheard, even though FlightFeed has already posted them.

Pickup as of asOf means the pickup that the trip would have after applying only the messages received by asOf, in the order that those messages arrived, using the same rules as section 5 and section 6. Messages with a later source time are left out of that rebuild, including any effect they had on the watermark.

A trip is stale when both are true:

1. Its pickup as of asOf is strictly after asOf. A pickup equal to asOf isn't stale. A pickup already in the past isn't stale.
2. Either the flight hadn't received any message by asOf, or the newest source time among messages received by asOf is strictly more than 6 hours before asOf. A message exactly 6 hours old isn't stale.

A manual trip stays on this list when the two tests above are true. A cancelled trip stays on this list when those tests are true.

The newest source time in clause 2 is the newest sourceTimestamp among messages received by asOf.

## 9. HTTP

### 9.1 POST /webhooks/flight-update

Body is one message, with the fields in section 4.2.

- Applied, duplicate, ignored as older, or didn't match a trip: 200
- Malformed body: 400, and the service doesn't store it

The response body isn't part of the contract. Callers, including FlightFeed, learn what happened by calling the GET endpoints. A second POST of the same message still returns 200 and leaves every GET result unchanged.

### 9.2 GET /trips/{tripId}

The service returns 404 when the id is unknown.

A 200 response has this body:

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

pickupTime and cancelled are the current values, after every message received so far. history is the full list from section 7. Instants use a Z suffix.

### 9.3 GET /trips/stale?asOf={timestamp}

The service returns 400 when asOf is missing or doesn't parse as a UTC instant.

A 200 response has this body:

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

pickupTime is the pickup as of asOf. It isn't a newer value written by a message produced after asOf.

reason is no_update or update_older_than_6_hours. newestUpdateAt is the newest source time received by asOf, or null when the flight hadn't received any message by asOf.

trips is sorted by tripId ascending. An empty list is 200 with "trips": [].

## 10. FlightFeed

FlightFeed reads flight_updates.json as a JSON array and POSTs each element to /webhooks/flight-update in index order. It mustn't sort by sourceTimestamp or by updateId.

Running it twice against the same database must leave every trip's pickup, cancellation flag, and history identical to the result of running it once.

## 11. Worked examples

These use real rows from the files.

### 11.1 Newer news replaces a larger delay : T1001

Flight OO3245 on 2027-01-14, airport to hotel. Booked pickup 2027-01-14T18:05:00Z (arrival 17:50 + 15).

In file order the service sees:

1. U0001 at 02:27, estimated arrival 17:50. Formula returns 18:05, which is already stored. Watermark becomes 02:27. The history stays empty.
2. U0004 at 04:39, estimated arrival 18:10. Pickup becomes 2027-01-14T18:25:00Z. The history gains 1 entry.
3. U0003 at 03:54, estimated arrival 18:20. The source time is older than 04:39, so the service ignores it, even though 18:20 is a bigger delay.
4. U0002 at 03:06. The service ignores it.

A message for OO3245 dated 2027-01-13, and the messages for OO3245 dated 2027-01-15, belong to other flights. They don't touch T1001. The 15 January trip is T1031.

### 11.2 Two accepted moves, then a duplicate : T1004

Flight WN3630 on 2027-01-14, hotel to airport. Booked pickup 2027-01-14T12:15:00Z.

1. U0014 at 05:25, estimated departure 14:10. Pickup becomes 12:40.
2. U0013 at 04:42 and U0012 at 04:02 are older. The service ignores them.
3. U0015 at 06:17, estimated departure 14:00. Pickup becomes 2027-01-14T12:30:00Z.
4. The file contains U0015 a second time. The duplicate doesn't change anything.

The 15 January trip T1034 and the 13 January message for WN3630 are other flights.

### 11.3 Cancellation arrives before the delays : T1016

Flight DL4916 on 2027-01-14, hotel to airport. Booked pickup 2027-01-14T18:00:00Z.

The first message in the whole file is U0055, CANCELLED, source time 13:35, estimated times null. The service marks T1016 cancelled and leaves the pickup at 2027-01-14T18:00:00Z. History has one cancelled entry. The delay messages for this flight are all earlier than 13:35, so they are ignored when they arrive later in the file. They mustn't move the pickup to 18:35.

### 11.4 Same flight number, other day : T1009

Flight DL1479 on 2027-01-14 doesn't appear in the file. The only DL1479 message is dated 2027-01-13. T1009 stays at 2027-01-14T19:00:00Z, cancelled is false, and the history is empty.

### 11.5 Manual override : T1006

Flight DL1794 on 2027-01-14, hotel to airport. Pickup stays 2027-01-14T18:20:00Z for the whole file. History contains 2 skipped entries, for the 2 messages that actually advanced the watermark (U0024 at 16:30 and U0025 at 17:26). Older messages for that flight don't produce a skip entry.

### 11.6 On-time news arrived first : T1022

Flight 5X419 on 2027-01-14. U0076 at 12:37 is a SCHEDULED message, and the formula returns the booked pickup 2027-01-14T18:45:00Z. The history stays empty. The delay messages for this flight have earlier source times and appear later in the file, so they are ignored. After the file is posted the pickup is still 18:45 and the history is empty. Posting those delays first, and U0076 afterwards, would record the delay moves and then the return to 18:45. Tests of the rule use that second order. The section 12 check uses the first.

### 11.7 Stale at 20:00

After the full file, asOf=2027-01-14T20:00:00Z returns 18 trips (section 12.2).

Two boundaries from that same moment:

- T1032 is stale. Pickup as of 20:00 is 2027-01-15T05:40:00Z, which is still in the future. The newest news received by 20:00 is 2027-01-14T13:46:00Z, which is 6 hours 14 minutes old.
- T1030 isn't stale. Pickup as of 20:00 is 2027-01-14T20:20:00Z, so it is still upcoming, but the newest news is 2027-01-14T18:25:00Z, only 95 minutes old.
- T1037 and T1045 are manual and are still on the list. At 20:00 those flights hadn't produced any message yet, and their pickups are on 15 January.
- T1009 and T1028 don't match any message and aren't on the list, because their pickups (19:00 and 03:30 on 14 January) are already before 20:00.
- T1016 is cancelled and isn't on the list, because its pickup is 18:00.

## 12. Expected result of the supplied file in file order

Apply sections 5 and 6 in file order, after the load in section 4.1. Duplicate ids are ignored. Then the current state is:

### 12.1 Every trip

Hist is the number of history entries. Moved means the pickup differs from the loaded value. A2H means airport to hotel. H2A means hotel to airport. A row that doesn't say cancelled has cancelled set to false. A row that doesn't say manual has manualOverride set to false. A row that doesn't say moved still has the pickup from the file.

- T1001: Flight OO3245, Date 2027-01-14, Dir A2H, Pickup 2027-01-14T18:25:00Z, Hist 1, Moved yes
- T1002: Flight UA3861, Date 2027-01-14, Dir H2A, Pickup 2027-01-14T13:20:00Z, Hist 1, Moved yes
- T1003: Flight OO2366, Date 2027-01-14, Dir A2H, Pickup 2027-01-14T09:30:00Z, Hist 1, Moved yes
- T1004: Flight WN3630, Date 2027-01-14, Dir H2A, Pickup 2027-01-14T12:30:00Z, Hist 2, Moved yes
- T1005: Flight UA1143, Date 2027-01-14, Dir A2H, Pickup 2027-01-14T13:50:00Z, Hist 1, Moved yes
- T1006: Flight DL1794, Date 2027-01-14, Dir H2A, Manual yes, Pickup 2027-01-14T18:20:00Z, Hist 2
- T1007: Flight 5X3679, Date 2027-01-14, Dir A2H, Pickup 2027-01-14T08:55:00Z, Hist 2, Moved yes
- T1008: Flight WN3227, Date 2027-01-14, Dir H2A, Pickup 2027-01-14T11:30:00Z, Hist 1, Moved yes
- T1009: Flight DL1479, Date 2027-01-14, Dir A2H, Pickup 2027-01-14T19:00:00Z, Hist 0
- T1010: Flight DL5060, Date 2027-01-14, Dir H2A, Pickup 2027-01-14T08:40:00Z, Hist 1, Moved yes
- T1011: Flight OO4677, Date 2027-01-14, Dir A2H, Pickup 2027-01-14T14:25:00Z, Hist 1, Moved yes
- T1012: Flight OO5107, Date 2027-01-14, Dir H2A, Pickup 2027-01-14T21:30:00Z, Hist 3, Moved yes
- T1013: Flight UA3134, Date 2027-01-14, Dir A2H, Manual yes, Pickup 2027-01-14T15:45:00Z, Hist 2
- T1014: Flight DL3325, Date 2027-01-14, Dir H2A, Pickup 2027-01-14T15:30:00Z, Hist 2, Moved yes
- T1015: Flight UA4951, Date 2027-01-14, Dir A2H, Pickup 2027-01-14T17:45:00Z, Hist 1, Moved yes
- T1016: Flight DL4916, Date 2027-01-14, Dir H2A, Cancelled yes, Pickup 2027-01-14T18:00:00Z, Hist 1
- T1017: Flight OO5646, Date 2027-01-14, Dir A2H, Pickup 2027-01-14T09:05:00Z, Hist 2, Moved yes
- T1018: Flight UA654, Date 2027-01-14, Dir H2A, Pickup 2027-01-14T17:40:00Z, Hist 2, Moved yes
- T1019: Flight DL3712, Date 2027-01-14, Dir A2H, Pickup 2027-01-14T23:45:00Z, Hist 3, Moved yes
- T1020: Flight 5X2991, Date 2027-01-14, Dir H2A, Manual yes, Pickup 2027-01-14T16:35:00Z, Hist 2
- T1021: Flight DL3611, Date 2027-01-14, Dir A2H, Pickup 2027-01-14T22:10:00Z, Hist 2, Moved yes
- T1022: Flight 5X419, Date 2027-01-14, Dir H2A, Pickup 2027-01-14T18:45:00Z, Hist 0
- T1023: Flight DL323, Date 2027-01-14, Dir A2H, Pickup 2027-01-15T01:10:00Z, Hist 2, Moved yes
- T1024: Flight WN5388, Date 2027-01-14, Dir H2A, Pickup 2027-01-14T19:00:00Z, Hist 2, Moved yes
- T1025: Flight OO3817, Date 2027-01-14, Dir A2H, Pickup 2027-01-14T14:00:00Z, Hist 1, Moved yes
- T1026: Flight OO1084, Date 2027-01-14, Dir H2A, Pickup 2027-01-14T15:10:00Z, Hist 1, Moved yes
- T1027: Flight 5X3505, Date 2027-01-14, Dir A2H, Pickup 2027-01-14T14:05:00Z, Hist 1, Moved yes
- T1028: Flight DL3178, Date 2027-01-14, Dir H2A, Pickup 2027-01-14T03:30:00Z, Hist 0
- T1029: Flight 5X5878, Date 2027-01-14, Dir A2H, Pickup 2027-01-14T15:20:00Z, Hist 1, Moved yes
- T1030: Flight 5X4297, Date 2027-01-14, Dir H2A, Pickup 2027-01-14T20:20:00Z, Hist 3, Moved yes
- T1031: Flight OO3245, Date 2027-01-15, Dir A2H, Pickup 2027-01-15T19:10:00Z, Hist 1, Moved yes
- T1032: Flight UA3861, Date 2027-01-15, Dir H2A, Pickup 2027-01-15T05:40:00Z, Hist 1, Moved yes
- T1033: Flight OO2366, Date 2027-01-15, Dir A2H, Pickup 2027-01-15T09:30:00Z, Hist 1, Moved yes
- T1034: Flight WN3630, Date 2027-01-15, Dir H2A, Pickup 2027-01-15T09:00:00Z, Hist 2, Moved yes
- T1035: Flight DL4822, Date 2027-01-15, Dir A2H, Pickup 2027-01-15T22:05:00Z, Hist 1, Moved yes
- T1036: Flight 5X1000, Date 2027-01-15, Dir H2A, Pickup 2027-01-15T10:10:00Z, Hist 2, Moved yes
- T1037: Flight 5X5531, Date 2027-01-15, Dir A2H, Manual yes, Pickup 2027-01-15T08:40:00Z, Hist 2
- T1038: Flight 5X1300, Date 2027-01-15, Dir H2A, Pickup 2027-01-15T09:20:00Z, Hist 1, Moved yes
- T1039: Flight OO3710, Date 2027-01-15, Dir A2H, Pickup 2027-01-15T09:00:00Z, Hist 2, Moved yes
- T1040: Flight DL1387, Date 2027-01-15, Dir H2A, Pickup 2027-01-15T17:40:00Z, Hist 0
- T1041: Flight UA2686, Date 2027-01-15, Dir A2H, Pickup 2027-01-15T17:15:00Z, Hist 0
- T1042: Flight OO3849, Date 2027-01-15, Dir H2A, Pickup 2027-01-15T16:50:00Z, Hist 4, Moved yes
- T1043: Flight UA3146, Date 2027-01-15, Dir A2H, Pickup 2027-01-15T14:30:00Z, Hist 3, Moved yes
- T1044: Flight UA983, Date 2027-01-15, Dir H2A, Pickup 2027-01-15T17:50:00Z, Hist 2, Moved yes
- T1045: Flight WN3188, Date 2027-01-15, Dir A2H, Manual yes, Pickup 2027-01-15T16:45:00Z, Hist 1
- T1046: Flight 5X2322, Date 2027-01-15, Dir H2A, Pickup 2027-01-15T04:40:00Z, Hist 1, Moved yes
- T1047: Flight OO3436, Date 2027-01-15, Dir A2H, Pickup 2027-01-15T11:45:00Z, Hist 1, Moved yes
- T1048: Flight UA2305, Date 2027-01-15, Dir H2A, Pickup 2027-01-15T18:05:00Z, Hist 1, Moved yes
- T1049: Flight OO922, Date 2027-01-15, Dir A2H, Pickup 2027-01-16T00:35:00Z, Hist 2, Moved yes
- T1050: Flight UA4920, Date 2027-01-15, Dir H2A, Pickup 2027-01-15T10:20:00Z, Hist 1, Moved yes

File order moves 39 pickups. The only cancelled trip is T1016. T1049's pickup falls on 16 January. The flight date stays 15 January.

### 12.2 Stale at 2027-01-14T20:00:00Z

There are 18 trips, in this order. newestUpdateAt is as of 20:00, which is null when the flight's first message is produced after 20:00.

- T1012: Reason update_older_than_6_hours, Pickup as of 20:00 2027-01-14T21:30:00Z, Newest update as of 20:00 2027-01-14T04:32:00Z
- T1019: Reason update_older_than_6_hours, Pickup as of 20:00 2027-01-14T23:45:00Z, Newest update as of 20:00 2027-01-14T09:57:00Z
- T1021: Reason update_older_than_6_hours, Pickup as of 20:00 2027-01-14T22:10:00Z, Newest update as of 20:00 2027-01-13T23:28:00Z
- T1023: Reason update_older_than_6_hours, Pickup as of 20:00 2027-01-15T01:10:00Z, Newest update as of 20:00 2027-01-14T11:58:00Z
- T1031: Reason no_update, Pickup as of 20:00 2027-01-15T18:30:00Z
- T1032: Reason update_older_than_6_hours, Pickup as of 20:00 2027-01-15T05:40:00Z, Newest update as of 20:00 2027-01-14T13:46:00Z
- T1034: Reason no_update, Pickup as of 20:00 2027-01-15T08:45:00Z
- T1035: Reason no_update, Pickup as of 20:00 2027-01-15T21:35:00Z
- T1037: Reason no_update, Pickup as of 20:00 2027-01-15T08:40:00Z
- T1038: Reason no_update, Pickup as of 20:00 2027-01-15T08:55:00Z
- T1039: Reason no_update, Pickup as of 20:00 2027-01-15T08:30:00Z
- T1040: Reason no_update, Pickup as of 20:00 2027-01-15T17:40:00Z
- T1041: Reason no_update, Pickup as of 20:00 2027-01-15T17:15:00Z
- T1042: Reason no_update, Pickup as of 20:00 2027-01-15T15:40:00Z
- T1044: Reason no_update, Pickup as of 20:00 2027-01-15T17:00:00Z
- T1045: Reason no_update, Pickup as of 20:00 2027-01-15T16:45:00Z
- T1048: Reason update_older_than_6_hours, Pickup as of 20:00 2027-01-15T18:05:00Z, Newest update as of 20:00 2027-01-14T08:55:00Z
- T1049: Reason no_update, Pickup as of 20:00 2027-01-15T23:45:00Z

There are 7 trips that are still upcoming at 20:00 and aren't stale, because their newest news is inside the 6 hours: T1030, T1033, T1036, T1043, T1046, T1047, T1050.

T1040 and T1041 still have an empty history after the full file. The other no_update trips receive a message after 20:00. T1031 is 18:30 in this list and 19:10 after the full file. The stale response must show the as-of pickup.

## 13. Tests the exercise requires

Each of these is a behavior test, in addition to section 12.

- Duplicate. Post the same message twice, including a message that changes a pickup. Afterwards there is 1 history entry for that change, and the pickup equals the result of 1 delivery.
- Out of order. Post a newer delay, then an older delay with a different estimated time. Afterwards the pickup and the history match the newer message only.
- Wrong day. Post a message that has the same flight number as a trip and a different flightDate. Afterwards that trip is unchanged.
- Manual override. Post a delay for a manual trip. Afterwards the pickup is unchanged and there is 1 skipped history entry.
- Cancellation. Post a cancellation for a trip, with estimated times null, before an older delay. Afterwards the trip is cancelled. The pickup is the value from before the cancellation. The later older delay doesn't change it.

A test that posts messages in an order other than the file is asserting the rules. It isn't asserting section 12. Section 12 is the assertion for FlightFeed.

## 14. Decisions taken where the brief is quiet

These choices are part of the contract.

1. Stale uses source time. "Received at or before asOf" means sourceTimestamp <= asOf. Using the server's receive time would make the 20:00 check depend on the day FlightFeed is run.
2. Stale is recomputed from the log. The current pickup column, after the full file, includes news produced after 20:00. The endpoint rebuilds the pickup from messages received by asOf.
3. Cancellation freezes the pickup then in effect. It doesn't rebuild the pickup from older delays that haven't been applied yet.
4. A later non-cancelled message clears the flag and applies the formula (section 6.4).
5. Equal source times are applied when the ids differ. Duplicates never reach that comparison.
6. History records effects. It doesn't record the raw feed. Ignored and duplicate messages stay out of the trip history.
7. SCHEDULED and DELAYED share the formula. The status doesn't change the formula.
8. One message can update many trips with the same flight number and flight date.

## 15. Out of scope

- A user interface is outside this contract. The page in the ui folder is extra.
- Authentication, retries, monitoring, and alerting inside the running service. The brief asks for those as README notes about a 24/7 operation. They aren't features of this exercise.
- Creating, editing, or deleting trips through an API.
- More than one process writing messages at the same time. The design protects the watermark so a double delivery can't corrupt it. The required proof is FlightFeed run in file order, plus the tests in section 13.
