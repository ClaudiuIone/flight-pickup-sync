# CrewPickup — specification

CrewPickup keeps crew van pickup times lined up with flight news. This document is the behavior contract. It says what the service does. The technical design says how it is built.

The source brief is `TAKE_HOME.md`. The supplied files are `trips.json` (50 trips) and `flight_updates.json` (212 messages). All times in those files, and in this service, are UTC.

## 1. The situation

654 Global drives airline crews between airports and hotels. Each drive is a **trip**. Each trip has a **pickup time**: when the van collects the crew.

That time depends on the flight.

- **Airport → hotel.** The crew is on the inbound flight. The van collects them after landing. Pickup = estimated arrival + 15 minutes.
- **Hotel → airport.** The crew is at the hotel. The van must deliver them before departure. Pickup = estimated departure − 90 minutes.

An outside system watches flights and produces a **message** each time it has news: still on schedule, delayed, or cancelled. That stream of messages is the **feed**.

In this exercise the outside system is not live. `flight_updates.json` is a recording of the feed. A **replay** is a program we write that reads that file from top to bottom and hands each message to the service, in that order, as if the news were just arriving.

## 2. What the service does

1. Load the 50 trips into PostgreSQL before any message is processed.
2. Accept one flight message at a time on `POST /webhooks/flight-update`.
3. Keep each trip's pickup time correct as messages arrive, and keep a history of every change.
4. Return one trip, including that history, on `GET /trips/{tripId}`.
5. Return the trips a dispatcher should look at on `GET /trips/stale?asOf={timestamp}`.
6. Provide a replay script that posts every message in file order.

No screen, no login, and no other API are part of this exercise.

## 3. Words

| Word | Meaning |
|---|---|
| Trip | One van job. Identified by `tripId`. |
| Flight | One flight on one date. Identified by `flightNumber` + `flightDate` together. `OO3245` on 14 January and `OO3245` on 15 January are two flights. |
| Message | One object from the feed. Identified by `updateId`. |
| Source time | The message's `sourceTimestamp`: when the feed produced that news. This is not the time our server happened to receive the HTTP call. |
| Applied | The service accepted the message as the newest news for that flight and advanced that flight's watermark to its source time. |
| Watermark | The newest source time already applied to a flight. |
| Pickup | The current van time stored on the trip. |
| History | The ordered list of changes and recorded skips for one trip. |
| Replay | Posting `flight_updates.json` to the webhook in file order. |

`market`, `airport`, `hotel`, and `crewCount` are present on trips and are not used by any rule. The loader must accept them. No behavior may depend on them.

## 4. Data the service starts from

### 4.1 A trip

From `trips.json`:

| Field | Meaning |
|---|---|
| `tripId` | Stable id, such as `T1001`. |
| `flightNumber` | Such as `OO3245`. |
| `flightDate` | Calendar date of the flight, `YYYY-MM-DD`. |
| `direction` | `AIRPORT_TO_HOTEL` or `HOTEL_TO_AIRPORT`. |
| `scheduledFlightTime` | The original arrival (airport → hotel) or original departure (hotel → airport). |
| `pickupTime` | The van time booked before any message. |
| `manualOverride` | When `true`, messages must not change `pickupTime`. |

After loading, and before any message:

- All 50 trips exist.
- `pickupTime` and `manualOverride` match the file.
- No trip is cancelled.
- Every history is empty.

The 45 trips with `manualOverride: false` already satisfy the pickup formula against `scheduledFlightTime`. The five manual trips are each 20 minutes earlier than that formula. Those five pickups must still be the file values: T1006 `18:20`, T1013 `15:45`, T1020 `16:35`, T1037 `08:40`, T1045 `16:45`, on the dates in the file.

Loading trips again after messages have been processed is out of scope. The replay runs against a database that was loaded once and has then only been changed by the webhook.

### 4.2 A message

From `flight_updates.json`:

| Field | Meaning |
|---|---|
| `updateId` | Stable id, such as `U0004`. The idempotency key. |
| `flightNumber` | Flight number this news is about. |
| `flightDate` | Flight date this news is about. |
| `status` | `SCHEDULED`, `DELAYED`, or `CANCELLED`. |
| `scheduledDeparture`, `scheduledArrival` | Timetable times. Not used to compute the pickup. |
| `estimatedDeparture`, `estimatedArrival` | The times the pickup formula uses. Both are null on the cancelled message. |
| `sourceTimestamp` | When the feed produced this news. |

The file contains 212 objects and 190 distinct `updateId` values. The 22 repeats are the same id and the same body, appearing later in the file.

## 5. Accepting one message

Process each message on its own, in the order it arrives. Do not sort the feed first. The result of the supplied replay is defined by file order plus the rules below.

For one message, in this order:

1. **Malformed.** If a required field is missing, a timestamp or date does not parse, or `status` is not one of the three values, reject the message. Store nothing. This does not happen in the supplied file.
2. **Duplicate.** If this `updateId` was already received, stop. Do not change any trip, watermark, or history. A second delivery is a success, not an error. The first stored body wins even if a later delivery with the same id carried different fields.
3. **Remember the id.** Store the message so a later duplicate can be recognized, including when the next steps ignore it or match no trip.
4. **No such flight in the trips.** `flightNumber` and `flightDate` together match zero trips. Stop after storing the id. This includes every message dated 2027-01-13. Those messages must not change a trip on another date that happens to reuse the flight number.
5. **Older news.** The flight already has a watermark, and this message's source time is strictly earlier than that watermark. Stop. Do not change pickups, cancellation, or history.
6. **Apply.** Set the flight watermark to this message's source time. Then apply the message to every matching trip, as in section 6.

A source time equal to the watermark is not older. It is applied. The supplied file never has two different ids with the same source time on the same flight; the only equal times are duplicate ids, and step 2 already stopped those.

`SCHEDULED` and `DELAYED` use the same pickup formula. A `SCHEDULED` message is real news. It can move a pickup back to the timetable time after an earlier delay.

## 6. Applying a message to a trip

A message applies separately to each trip with that `flightNumber` and `flightDate`. The supplied file has one trip per flight. The service must still update every match if there is more than one.

### 6.1 Pickup formula

For `SCHEDULED` and `DELAYED`:

- `AIRPORT_TO_HOTEL`: pickup = `estimatedArrival` + 15 minutes.
- `HOTEL_TO_AIRPORT`: pickup = `estimatedDeparture` − 90 minutes.

Both estimated times are required for those two statuses. If either is missing, reject the message as malformed (section 5 step 1) before any watermark moves.

The new pickup replaces the stored pickup. It is not a delta added to the previous pickup. A later message may name an earlier estimated time than an older message; the van moves earlier when that later message is the one that gets applied.

### 6.2 Manual override

If `manualOverride` is true, the pickup value does not change.

If this message was applied (it passed section 5 and moved the watermark), record one history entry: the update was skipped because of the manual override. `from` and `to` are both the pickup that was left in place.

An older message that stopped at section 5 step 5 is not a skip. It produces no history entry.

A manual trip can still be marked cancelled by section 6.3. The supplied file has no message that is both a cancellation and a match for a manual trip.

### 6.3 Cancellation

A `CANCELLED` message does not change the pickup. Its estimated times are null and must not be fed to the formula.

When the trip is not already cancelled, mark it cancelled and record that change (`false` → `true`). When it is already cancelled, record nothing further for the flag.

The pickup left in place is whatever the trip held when this cancellation was applied. Older delay messages that arrive afterwards are ignored because they are behind the watermark. They must not move the pickup after the cancellation has been applied.

### 6.4 A later message that is not a cancellation

If a `SCHEDULED` or `DELAYED` message is applied to a trip that is currently cancelled, clear the cancellation (`true` → `false`) and then run the pickup formula, including the manual-override rule. The supplied file never does this. The rule is here so a cancellation is the news that the flight is cancelled as of that source time, not a permanent lock.

### 6.5 When the pickup value does not change

If the formula produces the same instant the trip already has, write no pickup history entry. The watermark still moves, and a manual trip still gets its skip entry.

## 7. History

`GET /trips/{tripId}` returns every recorded change, oldest first, in the order they were recorded.

Each entry has:

| Field | Meaning |
|---|---|
| `updateId` | The message that caused it. |
| `at` | That message's `sourceTimestamp`. |
| `change` | `pickupTime`, `cancelled`, or `skipped`. |
| `from` | Previous value. |
| `to` | New value. For `skipped`, `from` and `to` are the same pickup time. |

One applied message may record more than one entry on the same trip. Clearing a cancellation and changing the pickup are two entries with the same `updateId`.

These do not create history entries:

- the original pickup loaded from `trips.json`
- a duplicate `updateId`
- a message ignored as older
- a message for a different flight date
- an applied `SCHEDULED` or `DELAYED` message whose formula returns the pickup already stored

## 8. Stale trips

`GET /trips/stale?asOf={timestamp}` answers a point-in-time question. `asOf` is an instant, not "whatever time it is on the machine running the replay."

**Received by `asOf`** means: a stored message for that same flight (`flightNumber` + `flightDate`) whose `sourceTimestamp` is less than or equal to `asOf`. Wall-clock time of the HTTP request is not used. That is what makes `asOf=2027-01-14T20:00:00Z` a stable check after the whole file has been replayed. Messages produced after 20:00 count as not yet heard, even though the replay has already posted them.

**Pickup as of `asOf`** means the pickup the trip would have after applying only the messages received by `asOf`, in the order those messages arrived, using the same rules as section 5 and section 6. Messages with a later source time are left out of that replay, including any effect they had on the watermark.

A trip is stale when both are true:

1. Its pickup as of `asOf` is strictly after `asOf`. A pickup equal to `asOf` is not stale. A pickup already in the past is not stale.
2. Either no message for that flight was received by `asOf`, or the newest source time among messages received by `asOf` is strictly more than 6 hours before `asOf`. A message exactly 6 hours old is not stale.

Manual trips and cancelled trips are included. Neither flag removes a trip from this list.

The newest source time in clause 2 is the newest `sourceTimestamp` among messages received by `asOf`, which is the watermark of that reduced stream.

## 9. HTTP

### 9.1 `POST /webhooks/flight-update`

Body is one message, with the fields in section 4.2.

| Outcome | Status |
|---|---|
| Applied, duplicate, ignored as older, or matched no trip | `200` |
| Malformed body | `400`, and nothing is stored |

The response body is not part of the contract. Callers, including the replay script, learn what happened by calling the GET endpoints. A second POST of the same message still returns `200` and leaves every GET result unchanged.

### 9.2 `GET /trips/{tripId}`

`404` when the id is unknown.

`200` body:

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

`pickupTime` and `cancelled` are the current values, after every message received so far. `history` is the full list from section 7. Instants use a `Z` suffix.

### 9.3 `GET /trips/stale?asOf={timestamp}`

`400` when `asOf` is missing or not a UTC instant.

`200` body:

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

`pickupTime` is the pickup as of `asOf`, not a newer value written by a message produced after `asOf`.

`reason` is `no_update` or `update_older_than_6_hours`. `newestUpdateAt` is the newest source time received by `asOf`, or null when there is none.

`trips` is sorted by `tripId` ascending. An empty list is `200` with `"trips": []`.

## 10. Replay script

The script reads `flight_updates.json` as a JSON array and POSTs each element to `/webhooks/flight-update` in index order. It must not sort by `sourceTimestamp` or by `updateId`.

Running it twice against the same database must leave every trip's pickup, cancellation flag, and history identical to the result of running it once.

## 11. Worked examples

These use real rows. They are the cases a reader should be able to replay by hand.

### 11.1 Newer news replaces a larger delay — T1001

Flight `OO3245` on 2027-01-14, airport → hotel. Booked pickup `2027-01-14T18:05:00Z` (arrival 17:50 + 15).

In file order the service sees:

1. `U0001` at 02:27, estimated arrival 17:50. Formula returns 18:05, which is already stored. Watermark becomes 02:27. No history entry.
2. `U0004` at 04:39, estimated arrival 18:10. Pickup becomes `2027-01-14T18:25:00Z`. One history entry.
3. `U0003` at 03:54, estimated arrival 18:20. Source time is older than 04:39. Ignored, even though 18:20 is a bigger delay.
4. `U0002` at 03:06. Ignored.

A message for `OO3245` dated 2027-01-13, and the messages for `OO3245` dated 2027-01-15, belong to other flights. They do not touch T1001. The 15 January trip is T1031.

### 11.2 Two accepted moves, then a duplicate — T1004

Flight `WN3630` on 2027-01-14, hotel → airport. Booked pickup `2027-01-14T12:15:00Z`.

1. `U0014` at 05:25, estimated departure 14:10. Pickup becomes 12:40.
2. `U0013` at 04:42 and `U0012` at 04:02 are older. Ignored.
3. `U0015` at 06:17, estimated departure 14:00. Pickup becomes `2027-01-14T12:30:00Z`.
4. The file contains `U0015` a second time. The duplicate changes nothing.

The 15 January trip T1034 and the 13 January message for `WN3630` are other flights.

### 11.3 Cancellation arrives before the delays — T1016

Flight `DL4916` on 2027-01-14, hotel → airport. Booked pickup `2027-01-14T18:00:00Z`.

The first message in the whole file is `U0055`, `CANCELLED`, source time 13:35, estimated times null. The service marks T1016 cancelled and leaves the pickup at `2027-01-14T18:00:00Z`. History has one `cancelled` entry. The delay messages for this flight are all earlier than 13:35, so they are ignored when they arrive later in the file. They must not move the pickup to 18:35.

### 11.4 Same flight number, other day — T1009

Flight `DL1479` on 2027-01-14 has no message in the file. The only `DL1479` message is dated 2027-01-13. T1009 stays at `2027-01-14T19:00:00Z`, not cancelled, with an empty history.

### 11.5 Manual override — T1006

Flight `DL1794` on 2027-01-14, hotel → airport. Pickup stays `2027-01-14T18:20:00Z` for the whole replay. History contains two `skipped` entries, for the two messages that actually advanced the watermark (`U0024` at 16:30 and `U0025` at 17:26). Older messages for that flight produce no skip entry.

### 11.6 On-time news arrived first — T1022

Flight `5X419` on 2027-01-14. `U0076` at 12:37 is a `SCHEDULED` message whose formula returns the booked pickup `2027-01-14T18:45:00Z`. No history entry. The delay messages for this flight have earlier source times and appear later in the file, so they are ignored. After the replay the pickup is still 18:45 and the history is empty. That is the correct file-order result. Posting those delays first, and `U0076` afterwards, would record the delay moves and then the return to 18:45. Tests of the rule use that second order. The replay assertion uses the first.

### 11.7 Stale at 20:00

After the full replay, `asOf=2027-01-14T20:00:00Z` returns 18 trips (section 12.2).

Two boundaries from that same moment:

- **T1032** is stale. Pickup as of 20:00 is `2027-01-15T05:40:00Z`, which is still in the future. The newest news received by 20:00 is `2027-01-14T13:46:00Z`, which is 6 hours 14 minutes old.
- **T1030** is not stale. Pickup as of 20:00 is `2027-01-14T20:20:00Z`, so it is still upcoming, but the newest news is `2027-01-14T18:25:00Z`, only 95 minutes old.
- **T1037** and **T1045** are manual and are still on the list. At 20:00 no message for those flights had been produced yet, and their pickups are on 15 January.
- **T1009** and **T1028** have no matching message and are not on the list, because their pickups (19:00 and 03:30 on 14 January) are already before 20:00.
- **T1016** is cancelled and is not on the list, because its pickup is 18:00.

## 12. Expected result of replaying the supplied file

Apply sections 5 and 6 in file order, after the load in section 4.1. Duplicate ids are ignored. Then the current state is:

### 12.1 Every trip

`Hist` is the number of history entries. `Moved` means the pickup differs from the loaded value.

| Trip | Flight | Date | Dir | Manual | Cancelled | Pickup | Hist | Moved |
|---|---|---|---|---|---|---|---|---|
| T1001 | OO3245 | 2027-01-14 | A2H | | | 2027-01-14T18:25:00Z | 1 | yes |
| T1002 | UA3861 | 2027-01-14 | H2A | | | 2027-01-14T13:20:00Z | 1 | yes |
| T1003 | OO2366 | 2027-01-14 | A2H | | | 2027-01-14T09:30:00Z | 1 | yes |
| T1004 | WN3630 | 2027-01-14 | H2A | | | 2027-01-14T12:30:00Z | 2 | yes |
| T1005 | UA1143 | 2027-01-14 | A2H | | | 2027-01-14T13:50:00Z | 1 | yes |
| T1006 | DL1794 | 2027-01-14 | H2A | yes | | 2027-01-14T18:20:00Z | 2 | |
| T1007 | 5X3679 | 2027-01-14 | A2H | | | 2027-01-14T08:55:00Z | 2 | yes |
| T1008 | WN3227 | 2027-01-14 | H2A | | | 2027-01-14T11:30:00Z | 1 | yes |
| T1009 | DL1479 | 2027-01-14 | A2H | | | 2027-01-14T19:00:00Z | 0 | |
| T1010 | DL5060 | 2027-01-14 | H2A | | | 2027-01-14T08:40:00Z | 1 | yes |
| T1011 | OO4677 | 2027-01-14 | A2H | | | 2027-01-14T14:25:00Z | 1 | yes |
| T1012 | OO5107 | 2027-01-14 | H2A | | | 2027-01-14T21:30:00Z | 3 | yes |
| T1013 | UA3134 | 2027-01-14 | A2H | yes | | 2027-01-14T15:45:00Z | 2 | |
| T1014 | DL3325 | 2027-01-14 | H2A | | | 2027-01-14T15:30:00Z | 2 | yes |
| T1015 | UA4951 | 2027-01-14 | A2H | | | 2027-01-14T17:45:00Z | 1 | yes |
| T1016 | DL4916 | 2027-01-14 | H2A | | yes | 2027-01-14T18:00:00Z | 1 | |
| T1017 | OO5646 | 2027-01-14 | A2H | | | 2027-01-14T09:05:00Z | 2 | yes |
| T1018 | UA654 | 2027-01-14 | H2A | | | 2027-01-14T17:40:00Z | 2 | yes |
| T1019 | DL3712 | 2027-01-14 | A2H | | | 2027-01-14T23:45:00Z | 3 | yes |
| T1020 | 5X2991 | 2027-01-14 | H2A | yes | | 2027-01-14T16:35:00Z | 2 | |
| T1021 | DL3611 | 2027-01-14 | A2H | | | 2027-01-14T22:10:00Z | 2 | yes |
| T1022 | 5X419 | 2027-01-14 | H2A | | | 2027-01-14T18:45:00Z | 0 | |
| T1023 | DL323 | 2027-01-14 | A2H | | | 2027-01-15T01:10:00Z | 2 | yes |
| T1024 | WN5388 | 2027-01-14 | H2A | | | 2027-01-14T19:00:00Z | 2 | yes |
| T1025 | OO3817 | 2027-01-14 | A2H | | | 2027-01-14T14:00:00Z | 1 | yes |
| T1026 | OO1084 | 2027-01-14 | H2A | | | 2027-01-14T15:10:00Z | 1 | yes |
| T1027 | 5X3505 | 2027-01-14 | A2H | | | 2027-01-14T14:05:00Z | 1 | yes |
| T1028 | DL3178 | 2027-01-14 | H2A | | | 2027-01-14T03:30:00Z | 0 | |
| T1029 | 5X5878 | 2027-01-14 | A2H | | | 2027-01-14T15:20:00Z | 1 | yes |
| T1030 | 5X4297 | 2027-01-14 | H2A | | | 2027-01-14T20:20:00Z | 3 | yes |
| T1031 | OO3245 | 2027-01-15 | A2H | | | 2027-01-15T19:10:00Z | 1 | yes |
| T1032 | UA3861 | 2027-01-15 | H2A | | | 2027-01-15T05:40:00Z | 1 | yes |
| T1033 | OO2366 | 2027-01-15 | A2H | | | 2027-01-15T09:30:00Z | 1 | yes |
| T1034 | WN3630 | 2027-01-15 | H2A | | | 2027-01-15T09:00:00Z | 2 | yes |
| T1035 | DL4822 | 2027-01-15 | A2H | | | 2027-01-15T22:05:00Z | 1 | yes |
| T1036 | 5X1000 | 2027-01-15 | H2A | | | 2027-01-15T10:10:00Z | 2 | yes |
| T1037 | 5X5531 | 2027-01-15 | A2H | yes | | 2027-01-15T08:40:00Z | 2 | |
| T1038 | 5X1300 | 2027-01-15 | H2A | | | 2027-01-15T09:20:00Z | 1 | yes |
| T1039 | OO3710 | 2027-01-15 | A2H | | | 2027-01-15T09:00:00Z | 2 | yes |
| T1040 | DL1387 | 2027-01-15 | H2A | | | 2027-01-15T17:40:00Z | 0 | |
| T1041 | UA2686 | 2027-01-15 | A2H | | | 2027-01-15T17:15:00Z | 0 | |
| T1042 | OO3849 | 2027-01-15 | H2A | | | 2027-01-15T16:50:00Z | 4 | yes |
| T1043 | UA3146 | 2027-01-15 | A2H | | | 2027-01-15T14:30:00Z | 3 | yes |
| T1044 | UA983 | 2027-01-15 | H2A | | | 2027-01-15T17:50:00Z | 2 | yes |
| T1045 | WN3188 | 2027-01-15 | A2H | yes | | 2027-01-15T16:45:00Z | 1 | |
| T1046 | 5X2322 | 2027-01-15 | H2A | | | 2027-01-15T04:40:00Z | 1 | yes |
| T1047 | OO3436 | 2027-01-15 | A2H | | | 2027-01-15T11:45:00Z | 1 | yes |
| T1048 | UA2305 | 2027-01-15 | H2A | | | 2027-01-15T18:05:00Z | 1 | yes |
| T1049 | OO922 | 2027-01-15 | A2H | | | 2027-01-16T00:35:00Z | 2 | yes |
| T1050 | UA4920 | 2027-01-15 | H2A | | | 2027-01-15T10:20:00Z | 1 | yes |

39 pickups move. The only cancelled trip is T1016. T1049's pickup falls on 16 January; the flight date stays 15 January.

### 12.2 Stale at `2027-01-14T20:00:00Z`

Eighteen trips, in this order. `newestUpdateAt` is as of 20:00, which is null when the flight's first message is produced after 20:00.

| Trip | Reason | Pickup as of 20:00 | Newest update as of 20:00 |
|---|---|---|---|
| T1012 | update_older_than_6_hours | 2027-01-14T21:30:00Z | 2027-01-14T04:32:00Z |
| T1019 | update_older_than_6_hours | 2027-01-14T23:45:00Z | 2027-01-14T09:57:00Z |
| T1021 | update_older_than_6_hours | 2027-01-14T22:10:00Z | 2027-01-13T23:28:00Z |
| T1023 | update_older_than_6_hours | 2027-01-15T01:10:00Z | 2027-01-14T11:58:00Z |
| T1031 | no_update | 2027-01-15T18:30:00Z | |
| T1032 | update_older_than_6_hours | 2027-01-15T05:40:00Z | 2027-01-14T13:46:00Z |
| T1034 | no_update | 2027-01-15T08:45:00Z | |
| T1035 | no_update | 2027-01-15T21:35:00Z | |
| T1037 | no_update | 2027-01-15T08:40:00Z | |
| T1038 | no_update | 2027-01-15T08:55:00Z | |
| T1039 | no_update | 2027-01-15T08:30:00Z | |
| T1040 | no_update | 2027-01-15T17:40:00Z | |
| T1041 | no_update | 2027-01-15T17:15:00Z | |
| T1042 | no_update | 2027-01-15T15:40:00Z | |
| T1044 | no_update | 2027-01-15T17:00:00Z | |
| T1045 | no_update | 2027-01-15T16:45:00Z | |
| T1048 | update_older_than_6_hours | 2027-01-15T18:05:00Z | 2027-01-14T08:55:00Z |
| T1049 | no_update | 2027-01-15T23:45:00Z | |

Seven trips are still upcoming at 20:00 and are not stale, because their newest news is inside the 6 hours: T1030, T1033, T1036, T1043, T1046, T1047, T1050.

Several of the `no_update` rows, including T1031 and T1049, do receive messages later in the file. Those messages are after 20:00, so they are outside this check. Their current pickup after the full replay may differ from the pickup in this table. The stale response must show the as-of pickup.

## 13. Tests the exercise requires

Each of these is a behavior test, in addition to the replay matching section 12.

| Case | What is posted | What must be true afterwards |
|---|---|---|
| Duplicate | The same message twice, including a message that changes a pickup | One history entry for that change. Pickup equals the result of one delivery. |
| Out of order | A newer delay, then an older delay with a different estimated time | Pickup and history match the newer message only. |
| Wrong day | A message whose flight number matches a trip and whose `flightDate` does not | That trip is unchanged. |
| Manual override | A delay for a manual trip | Pickup unchanged. One `skipped` history entry. |
| Cancellation | A cancellation for a trip, with estimated times null, posted before an older delay | Trip is cancelled. Pickup is the value from before the cancellation. The later older delay does not change it. |

A test that posts messages in an order other than the file is asserting the rules, not section 12. Section 12 is the assertion for the replay script.

## 14. Decisions taken where the brief is quiet

These are part of the contract. They are written down so the design does not reopen them.

1. **Stale uses source time.** "Received at or before `asOf`" means `sourceTimestamp <= asOf`. Using the server's receive time would make the 20:00 check depend on the day the replay is run.
2. **Stale is recomputed from the log.** The current pickup column, after the full replay, includes news produced after 20:00. The endpoint rebuilds the pickup from messages received by `asOf`.
3. **Cancellation freezes the pickup then in effect.** It does not rebuild the pickup from older delays that have not been applied yet.
4. **A later non-cancelled message clears the flag** and applies the formula (section 6.4).
5. **Equal source times are applied** when the ids differ. Duplicates never reach that comparison.
6. **History records effects, not the raw feed.** Ignored and duplicate messages stay out of the trip history.
7. **`SCHEDULED` and `DELAYED` share the formula.** Status does not gate the arithmetic.
8. **One message can update many trips** with the same flight number and flight date.

## 15. Out of scope

- A user interface.
- Authentication, retries, monitoring, and alerting inside the running service. The brief asks for those as README notes about a 24/7 operation, not as features in this exercise.
- Creating, editing, or deleting trips through an API.
- More than one process writing messages at the same time. The design may still protect the watermark so a double delivery cannot corrupt it. The required proof is a sequential replay plus the tests in section 13.
