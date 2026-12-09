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

1. Load the seed trips before any message is processed.
2. Accept a flight message at a time.
3. Keep each trip's pickup time correct as messages arrive, and keep a history of every change.
4. Return a trip, including that history.
5. Return the trips that a dispatcher should look at at a given time.
6. Provide FlightFeed, which posts every seed message in file order.

## 3. Words

- Trip: a van job. Its id identifies it, such as T1001.
- Flight: One flight on one date (e.g. OO3245 on 14 January and OO3245 on 15 January are different flights).
- Message: One update object from the feed
- Source time: When the feed produced that news
- Applied: The service accepted the message as the newest news for that flight and advanced that flight's watermark to its source time.
- Watermark: The newest source time applied to a flight.
- Pickup: The current van time stored on the trip.
- History: A ledger - the ordered list of changes and recorded skips for one trip.
- FlightFeed: The program that reads flight_updates.json from top to bottom and hands each message to the service.

## 4. Preloaded data

### 4.1 Trips

Initial seed from trips.json:

- Id, such as T1001. It doesn't change.
- Flight number, such as OO3245.
- Flight date: a calendar date, such as 2027-01-14.
- Direction: airport to hotel, or hotel to airport.
- Scheduled flight time: the original arrival (airport to hotel) or the original departure (hotel to airport).
- Pickup time: the van time booked before any message.
- Manual override: when this is set, messages mustn't change the pickup time.

After loading, and before any message:

- All the initial feed trips must exist.
- The pickup time and the manual override match the file.
- History is empty.

- Trips that aren't manual already have the pickup the formula would give from the scheduled flight time.
- For the manual trips, the pickup must not be modified
- After the first load, only messages change the trips.

### 4.2 Messages

Initial seed from flight_updates.json:

- Id, such as U0004. It doesn't change.
- Flight number: the flight this news is about.
- Flight date: the date this news is about.
- Status: scheduled, delayed, or cancelled.
- Scheduled departure and scheduled arrival: timetable times (not in use for the pickup formula)
- Estimated departure and estimated arrival: the times that the pickup formula uses (they're absent on a cancelled message)
- Source time: when the feed produced this news.

## 5. Accepting one message

Process each message on its own, in the order that it arrives.
For one message, execute these rules:

1. Malformed: if a required field is missing, a timestamp or date doesn't parse, or status isn't one of the three values, reject the message. 
2. Duplicate: if this message id was already received, stop, even if it may carry different fields.
3. The flight isn't among the trips: store the flight and then no further changes
4. Older news: when this message's source time is earlier than the related flight's watermark, stop (no further changes)
5. Apply the message time: set the related flight watermark to this message's source time.
6. Apply the message to every matching trip (see next section 6)

Edge cases:
- a source time equal to the watermark will be considered as applied
- duplicate source times on the same flight will be considered as duplicate ids
- a new flight message can move a pickup back to the original timetable time even after another earlier message specified a delay

## 6. Applying a message to a trip

- A message applies separately to each trip with that flight number and that flight date. 
- That is, the service must update every match even if there is more than one.

### 6.1 Pickup formula

For a scheduled message and a delayed message:

- Airport to hotel. Pickup = estimated arrival + 15 minutes.
- Hotel to airport. Pickup = estimated departure - 90 minutes.

Notes:
- If estimated arrival/departure time is missing, reject the message as malformed.
- The new pickup replaces the stored pickup (it isn't added on top of the previous pickup) and pickup times can move both later or earlier

### 6.2 Manual override

- If manual override is set/flagged, then flight messages will not change the existing pickup time.
- When a new related message comes in, record a ("skip") history entry: the update was skipped because of the manual override.
- A manual trip can still be marked cancelled by a cancellatio flight message

### 6.3 Cancellation

A cancelled message doesn't change the pickup. Its estimated times are absent, but it's a valid message because it would not be fed to the formula.

When the trip isn't already cancelled, mark it cancelled and record that change in history. When it is already cancelled, don't record another change for the flag.

Delay messages that arrive afterwards, but with older source times, will be ignored since they are behind the watermark.

### 6.4 A later message that isn't a cancellation

- If a scheduled or delayed message is applied to a trip that is currently cancelled, clear the cancellation (true to false) and then run the pickup formula
- Exception: if it's a manual trip, then don't run the formula. Just apply the same rules for a manual override (leave the pickup where it is, record a "skip")

### 6.5 When the pickup value doesn't change

If the formula produces the same time that the trip already has, don't write a new pickup history entry. Nothing changes for a manual trip: the history will still mention the skip.

## 7. History

The service returns every recorded change, oldest first, in the order that they were recorded (as part of the trip response - no separate history endpoint).

Each history entry names the message that caused it, its source time, the previous value and the new value.

Possible changes: the pickup changed, the trip was cancelled, or the update was skipped.

For a skip, the previous value and the new value are the same pickup time.

One message can record more than one entry: e.g., clearing a cancellation together with changing the pickup time.

## 8. Stale trips

- The user will be able to check the trips that are stale at a particular moment.
- A message counts as received by that particular moment when flight message source time is at or before that moment. 
- This will be done by "rebuilding" or replaying the messages up to that instant: getting the pickup time the trip would have after applying only the messages received by that instant, in the order that those messages arrived, using the same rules
- Messages with a later source time are left out of that rebuild

A trip is stale when all below are true:

1. Its pickup at that instant is strictly after that instant. A pickup equal to that instant isn't stale. A pickup already in the past isn't stale.
2. Either the flight hadn't received any message by that instant, or the latest source time among messages received by that instant is more than 2 hours before that instant. The number of hours is a setting. This service uses 2. A message that is exactly 2 hours old isn't stale.

- This includes manual trips (i.e., a manual trip stays on this list when the above statements are true).
- The same for a cancelled trip.

## 9. FlightFeed

- FlightFeed will execute the messages by their order in the seed file (i.e., it should not sort by source time or by other message property).
- Running it twice must leave every trip's pickup, cancellation flag, and history identical to the result of running it once.

## 10. Examples

These use real rows from the seed files.

### 10.1 Newer news replaces a larger delay : T1001

Flight OO3245 on 2027-01-14, airport to hotel. Booked pickup 2027-01-14T18:05:00Z (arrival 17:50 + 15).

In file order the service sees:

1. U0001 at 02:27, estimated arrival 17:50. Formula returns 18:05, which is already stored. Watermark becomes 02:27. The history stays empty.
2. U0004 at 04:39, estimated arrival 18:10. Pickup becomes 2027-01-14T18:25:00Z. The history gains 1 entry.
3. U0003 at 03:54, estimated arrival 18:20. The source time is older than 04:39, so the service ignores it, even though 18:20 is a bigger delay.
4. U0002 at 03:06. The service ignores it.

A message for OO3245 dated 2027-01-13, and the messages for OO3245 dated 2027-01-15, belong to other flights. They don't touch T1001. The 15 January trip is T1031.

### 10.2 Two accepted moves, then a duplicate : T1004

Flight WN3630 on 2027-01-14, hotel to airport. Booked pickup 2027-01-14T12:15:00Z.

1. U0014 at 05:25, estimated departure 14:10. Pickup becomes 12:40.
2. U0013 at 04:42 and U0012 at 04:02 are older. The service ignores them.
3. U0015 at 06:17, estimated departure 14:00. Pickup becomes 2027-01-14T12:30:00Z.
4. The file contains U0015 a second time. The duplicate doesn't change anything.

The 15 January trip T1034 and the 13 January message for WN3630 are other flights.

### 10.3 Cancellation arrives before the delays : T1016

Flight DL4916 on 2027-01-14, hotel to airport. Booked pickup 2027-01-14T18:00:00Z.

The first message in the whole file is U0055, a cancellation, source time 13:35. Its estimated times are absent. The service marks T1016 cancelled and leaves the pickup at 2027-01-14T18:00:00Z. History has one cancelled entry. The delay messages for this flight are all earlier than 13:35, so they are ignored when they arrive later in the file. They mustn't move the pickup to 18:35.

### 10.4 Same flight number, other day : T1009

Flight DL1479 on 2027-01-14 doesn't appear in the file. The only DL1479 message is dated 2027-01-13. T1009 stays at 2027-01-14T19:00:00Z, cancelled is false, and the history is empty.

### 10.5 Manual override : T1006

Flight DL1794 on 2027-01-14, hotel to airport. Pickup stays 2027-01-14T18:20:00Z for the whole file. History contains 2 skipped entries, for the 2 messages that actually advanced the watermark (U0024 at 16:30 and U0025 at 17:26). Older messages for that flight don't produce a skip entry.

### 10.6 On-time news arrived first : T1022

Flight 5X419 on 2027-01-14. U0076 at 12:37 is a scheduled message, and the formula returns the booked pickup 2027-01-14T18:45:00Z. The history stays empty. The delay messages for this flight have earlier source times and appear later in the file, so they are ignored. After the file is posted the pickup is still 18:45 and the history is empty. Posting those delays first, and U0076 afterwards, would record the delay moves and then the return to 18:45.

### 10.7 Stale at 20:00

After the full file, a check at 2027-01-14T20:00:00Z returns 22 trips.

Two boundaries from that same moment:

- T1032 is stale. Pickup as of 20:00 is 2027-01-15T05:40:00Z, which is still in the future. The newest news received by 20:00 is 2027-01-14T13:46:00Z, which is 6 hours 14 minutes old.
- T1030 isn't stale. Pickup as of 20:00 is 2027-01-14T20:20:00Z, so it is still upcoming, but the newest news is 2027-01-14T18:25:00Z, only 95 minutes old.
- T1037 and T1045 are manual and are still on the list. At 20:00 those flights hadn't produced any message yet, and their pickups are on 15 January.
- T1009 and T1028 don't match any message and aren't on the list, because their pickups (19:00 and 03:30 on 14 January) are already before 20:00.
- T1016 is cancelled and isn't on the list, because its pickup is 18:00.

## 11. Tests the exercise requires

Besides the file result in section 10, these cases have to hold.

- Duplicate. Post the same message twice, including a message that changes a pickup. Afterwards there is 1 history entry for that change, and the pickup equals the result of 1 delivery.
- Out of order. Post a newer delay, then an older delay with a different estimated time. Afterwards the pickup and the history match the newer message only.
- Wrong day. Post a message that has the same flight number as a trip and a different flight date. Afterwards that trip is unchanged.
- Manual override. Post a delay for a manual trip. Afterwards the pickup is unchanged and there is 1 skipped history entry.
- Cancellation. Post a cancellation for a trip, with estimated times null, before an older delay. Afterwards the trip is cancelled. The pickup is the value from before the cancellation. The later older delay doesn't change it.

The cases above can use any order that shows the rule.

## 12. Out of scope

- Authentication, retries, monitoring, and alerting inside the running service. The brief asks for those as notes about a 24/7 operation. They aren't features of this exercise.
- Creating, editing, or deleting trips after the initial load.
- More than one process writing messages at the same time.
