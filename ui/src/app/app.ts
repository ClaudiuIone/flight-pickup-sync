import { NgTemplateOutlet } from '@angular/common';
import { Component, signal } from '@angular/core';

interface HistoryItem {
  updateId: string;
  at: string;
  change: string;
  from: string | boolean;
  to: string | boolean;
}

interface Trip {
  tripId: string;
  flightNumber: string;
  flightDate: string;
  direction: string;
  scheduledFlightTime: string;
  pickupTime: string;
  manualOverride: boolean;
  cancelled: boolean;
  history: HistoryItem[];
}

interface StaleTrip {
  tripId: string;
  flightNumber: string;
  flightDate: string;
  direction: string;
  pickupTime: string;
  newestUpdateAt: string | null;
  reason: string;
}

interface StaleList {
  asOf: string;
  trips: StaleTrip[];
}

interface FlightBody {
  updateId: string;
  flightNumber: string;
  flightDate: string;
  status: string;
  scheduledDeparture: string;
  scheduledArrival: string;
  estimatedDeparture: string | null;
  estimatedArrival: string | null;
  sourceTimestamp: string;
}

interface Example {
  id: string;
  n: string;
  title: string;
  hint: string;
  lesson: string;
  kind: 'trip' | 'post' | 'stale';
  tripId?: string;
  body?: FlightBody;
  asOf?: string;
}

type Sent = { method: string; url: string; body?: string };

interface View {
  example: Example;
  sent: Sent;
  trip?: Trip | null;
  before?: Trip | null;
  after?: Trip | null;
  postStatus?: number;
  stale?: StaleList;
}

const delay: FlightBody = {
  updateId: 'U0004',
  flightNumber: 'OO3245',
  flightDate: '2027-01-14',
  status: 'DELAYED',
  scheduledDeparture: '2027-01-14T15:10:00Z',
  scheduledArrival: '2027-01-14T17:50:00Z',
  estimatedDeparture: '2027-01-14T15:30:00Z',
  estimatedArrival: '2027-01-14T18:10:00Z',
  sourceTimestamp: '2027-01-14T04:39:00Z',
};

const older: FlightBody = {
  updateId: 'U0001',
  flightNumber: 'OO3245',
  flightDate: '2027-01-14',
  status: 'SCHEDULED',
  scheduledDeparture: '2027-01-14T15:10:00Z',
  scheduledArrival: '2027-01-14T17:50:00Z',
  estimatedDeparture: '2027-01-14T15:10:00Z',
  estimatedArrival: '2027-01-14T17:50:00Z',
  sourceTimestamp: '2027-01-14T02:27:00Z',
};

const manualNews: FlightBody = {
  updateId: 'U0025',
  flightNumber: 'DL1794',
  flightDate: '2027-01-14',
  status: 'DELAYED',
  scheduledDeparture: '2027-01-14T20:10:00Z',
  scheduledArrival: '2027-01-14T21:45:00Z',
  estimatedDeparture: '2027-01-14T20:25:00Z',
  estimatedArrival: '2027-01-14T22:00:00Z',
  sourceTimestamp: '2027-01-14T17:26:00Z',
};

const cancel: FlightBody = {
  updateId: 'U0055',
  flightNumber: 'DL4916',
  flightDate: '2027-01-14',
  status: 'CANCELLED',
  scheduledDeparture: '2027-01-14T19:30:00Z',
  scheduledArrival: '2027-01-14T22:35:00Z',
  estimatedDeparture: null,
  estimatedArrival: null,
  sourceTimestamp: '2027-01-14T13:35:00Z',
};

const wrongDay: FlightBody = {
  updateId: 'U0187',
  flightNumber: 'DL1479',
  flightDate: '2027-01-13',
  status: 'DELAYED',
  scheduledDeparture: '2027-01-13T15:40:00Z',
  scheduledArrival: '2027-01-13T18:45:00Z',
  estimatedDeparture: '2027-01-13T16:40:00Z',
  estimatedArrival: '2027-01-13T19:45:00Z',
  sourceTimestamp: '2027-01-13T12:40:00Z',
};

const EXAMPLES: Example[] = [
  {
    id: 't1001',
    n: '01',
    title: 'Open a booked trip',
    hint: 'T1001, booked only',
    lesson:
      'T1001 is 3 crew going from PNS airport to the hotel. The booked pickup is 18:05 UTC. Until a message is applied, the history stays empty.',
    kind: 'trip',
    tripId: 'T1001',
  },
  {
    id: 'delay',
    n: '02',
    title: 'A delay moves the pickup',
    hint: 'Arrival 18:10 becomes pickup 18:25',
    lesson:
      "Airport to hotel uses estimated arrival plus 15 minutes. U0004 says OO3245 arrives at 18:10, so the pickup becomes 18:25. Sending it again doesn't change the pickup, because that update id is already stored.",
    kind: 'post',
    tripId: 'T1001',
    body: delay,
  },
  {
    id: 'older',
    n: '03',
    title: 'Older news is ignored',
    hint: 'U0001 is from 02:27',
    lesson:
      "U0001 is on time, and its source time is 02:27. If U0004 (04:39) is already applied, this older message doesn't move the pickup. A message counts only when its source time is at least as new as the newest source time already applied to that flight.",
    kind: 'post',
    tripId: 'T1001',
    body: older,
  },
  {
    id: 'manual',
    n: '04',
    title: 'A manual trip stays put',
    hint: 'T1006 ignores the new time',
    lesson:
      'T1006 is hotel to airport and marked manual. U0025 would otherwise set the pickup to 18:55 (departure 20:25 minus 90 minutes). The manual flag keeps 18:20 and records a skip.',
    kind: 'post',
    tripId: 'T1006',
    body: manualNews,
  },
  {
    id: 'cancel',
    n: '05',
    title: 'A cancellation leaves the pickup in place',
    hint: 'T1016 stays at 18:00',
    lesson:
      "T1016 is the hotel-to-airport trip for DL4916. Cancelling the flight doesn't recalculate the pickup. The pickup stays 18:00. The trip is marked cancelled.",
    kind: 'post',
    tripId: 'T1016',
    body: cancel,
  },
  {
    id: 'wrong-day',
    n: '06',
    title: 'Same flight number, wrong day',
    hint: '13 Jan news leaves T1009 alone',
    lesson:
      "T1009 is DL1479 on 14 Jan, pickup 19:00. U0187 is the same flight number on 13 Jan. A trip is one flight number on one date, so the 14 Jan trip doesn't change.",
    kind: 'post',
    tripId: 'T1009',
    body: wrongDay,
  },
  {
    id: 'stale',
    n: '07',
    title: 'Stale trips at 20:00',
    hint: 'Check for 14 Jan 20:00',
    lesson:
      "A trip is stale when its pickup is still after 20:00 and one of these is true. The flight hadn't sent any news at or before that moment. Or the newest such news is more than 2 hours old. That window is a setting. The pickup for T1001 is on the evening of 14 Jan, before 20:00, so T1001 isn't on this list. The list is the database on this machine, including any example that you already clicked.",
    kind: 'stale',
    asOf: '2027-01-14T20:00:00Z',
  },
];

@Component({
  selector: 'app-root',
  imports: [NgTemplateOutlet],
  templateUrl: './app.html',
  styleUrl: './app.css',
})
export class App {
  protected readonly examples = EXAMPLES;
  protected readonly activeId = signal(EXAMPLES[0].id);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly view = signal<View | null>(null);
  protected readonly lookupId = signal('T1004');

  constructor() {
    void this.run(EXAMPLES[0]);
  }

  protected async run(example: Example): Promise<void> {
    this.activeId.set(example.id);
    this.busy.set(true);
    this.error.set(null);
    try {
      if (example.kind === 'trip' && example.tripId) {
        const trip = await this.readTrip(example.tripId);
        this.view.set({
          example,
          trip,
          sent: { method: 'GET', url: `/trips/${example.tripId}` },
        });
      } else if (example.kind === 'post' && example.tripId && example.body) {
        const before = await this.readTrip(example.tripId);
        const response = await fetch('/webhooks/flight-update', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify(example.body),
        });
        const after = await this.readTrip(example.tripId);
        this.view.set({
          example,
          before,
          after,
          postStatus: response.status,
          sent: {
            method: 'POST',
            url: '/webhooks/flight-update',
            body: JSON.stringify(example.body, null, 2),
          },
        });
      } else if (example.kind === 'stale' && example.asOf) {
        const url = `/trips/stale?asOf=${encodeURIComponent(example.asOf)}`;
        const response = await fetch(url);
        if (!response.ok) {
          throw new Error(`The stale list returned ${response.status}.`);
        }
        const stale = (await response.json()) as StaleList;
        this.view.set({ example, stale, sent: { method: 'GET', url } });
      }
    } catch (caught) {
      this.view.set(null);
      this.error.set(caught instanceof Error ? caught.message : "The service didn't return a result.");
    } finally {
      this.busy.set(false);
    }
  }

  protected openLookup(event: Event): void {
    event.preventDefault();
    const tripId = this.lookupId().trim().toUpperCase();
    if (!tripId) {
      return;
    }
    void this.run({
      id: `lookup-${tripId}`,
      n: 'Id',
      title: `Trip ${tripId}`,
      hint: 'Typed id',
      lesson: `This is the trip that the service has stored for ${tripId} right now.`,
      kind: 'trip',
      tripId,
    });
  }

  protected clock(value: string | null | undefined): string {
    if (!value) {
      return 'Missing';
    }
    const match = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})/.exec(value);
    if (!match) {
      return value;
    }
    const months = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
    return `${Number(match[3])} ${months[Number(match[2]) - 1]} ${match[1]}, ${match[4]}:${match[5]} UTC`;
  }

  protected direction(value: string): string {
    if (value === 'AIRPORT_TO_HOTEL') {
      return 'Airport to hotel';
    }
    if (value === 'HOTEL_TO_AIRPORT') {
      return 'Hotel to airport';
    }
    return value;
  }

  protected changeLabel(change: string): string {
    if (change === 'pickupTime') {
      return 'Pickup';
    }
    if (change === 'cancelled') {
      return 'Cancelled';
    }
    if (change === 'skipped') {
      return 'Skipped, pickup kept';
    }
    return change;
  }

  protected valueLabel(value: string | boolean): string {
    if (typeof value === 'boolean') {
      return value ? 'yes' : 'no';
    }
    return this.clock(value);
  }

  protected reason(value: string): string {
    if (value === 'no_update') {
      return "The flight hadn't sent news by this time";
    }
    if (value === 'update_older_than_window') {
      return 'Newest news is more than 2 hours old';
    }
    return value;
  }

  protected happened(view: View): string {
    if (view.postStatus === undefined || !view.before || !view.after) {
      return '';
    }
    const pickupSame = view.before.pickupTime === view.after.pickupTime;
    const historyGrew = view.after.history.length - view.before.history.length;
    const sentences = [`The service answered ${view.postStatus}.`];
    sentences.push(
      pickupSame
        ? `Pickup stayed ${this.clock(view.after.pickupTime)}.`
        : `Pickup moved from ${this.clock(view.before.pickupTime)} to ${this.clock(view.after.pickupTime)}.`,
    );
    if (historyGrew === 0) {
      sentences.push("History didn't grow.");
    } else if (historyGrew === 1) {
      sentences.push('History gained 1 row.');
    } else {
      sentences.push(`History grew by ${historyGrew}.`);
    }
    if (view.before.cancelled !== view.after.cancelled) {
      sentences.push(view.after.cancelled ? 'The trip is now marked cancelled.' : 'The cancellation was cleared.');
    }
    return sentences.join(' ');
  }

  protected raw(view: View): string {
    return JSON.stringify(
      {
        before: view.before ?? undefined,
        after: view.after ?? view.trip ?? undefined,
        stale: view.stale ?? undefined,
      },
      null,
      2,
    );
  }

  private async readTrip(tripId: string): Promise<Trip | null> {
    let response: Response;
    try {
      response = await fetch(`/trips/${encodeURIComponent(tripId)}`);
    } catch {
      throw new Error("The API isn't answering. Start it, then use this page on port 8080.");
    }
    if (response.status === 404) {
      return null;
    }
    if (!response.ok) {
      throw new Error(`GET /trips/${tripId} returned ${response.status}.`);
    }
    return (await response.json()) as Trip;
  }
}
