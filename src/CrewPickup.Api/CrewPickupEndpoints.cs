using System.Text.Json;
using CrewPickup.Core;

namespace CrewPickup.Api;

public static class CrewPickupEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapPost("/webhooks/flight-update", AcceptFlightUpdate)
            .WithName("AcceptFlightUpdate")
            .WithTags("Flight updates")
            .WithSummary("Accept one flight message")
            .WithDescription(
                "Stores the message when it is valid. The same updateId can be posted again. A repeat doesn't change anything. " +
                "The response body is empty. A 400 response means the body was malformed. The service didn't store it.")
            .Accepts<FlightUpdateDocument>("application/json")
            .Produces(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest);

        app.MapGet("/trips/stale", GetStale)
            .WithName("GetStaleTrips")
            .WithTags("Trips")
            .WithSummary("List trips that need a dispatcher")
            .WithDescription(
                "A trip is stale when its pickup is after asOf and one of these is true. " +
                "The flight hadn't sent any news at or before that moment. Or the newest such news is older than the configured window. " +
                "asOf is a UTC instant, for example 2027-01-14T20:00:00Z.")
            .Produces<StaleListResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest);

        app.MapGet("/trips/{tripId}", GetTrip)
            .WithName("GetTrip")
            .WithTags("Trips")
            .WithSummary("Read one trip, its pickup, and its history")
            .WithDescription("The service returns 404 when that trip id isn't loaded. History records pickup changes, cancellations, and manual skips.")
            .Produces<TripResponse>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status404NotFound);
    }

    private static async Task<IResult> AcceptFlightUpdate(
        HttpRequest request,
        FlightUpdateService service,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        JsonDocument document;
        try
        {
            document = await JsonDocument.ParseAsync(request.Body, cancellationToken: cancellationToken);
        }
        catch (JsonException)
        {
            return Results.StatusCode(StatusCodes.Status400BadRequest);
        }

        using (document)
        {
            if (!MessageValidator.TryParse(document.RootElement, out FlightMessage message))
            {
                return Results.StatusCode(StatusCodes.Status400BadRequest);
            }

            AcceptOutcome outcome = await service.AcceptAsync(message, cancellationToken);
            loggerFactory.CreateLogger("CrewPickup").LogInformation(
                "Flight update {UpdateId} for {FlightNumber} on {FlightDate} finished as {Outcome}.",
                message.UpdateId,
                message.FlightNumber,
                message.FlightDate,
                outcome);
            return Results.StatusCode(StatusCodes.Status200OK);
        }
    }

    private static async Task<IResult> GetTrip(
        string tripId,
        ICrewPickupStore store,
        CancellationToken cancellationToken)
    {
        TripResult? trip = await store.ReadTripAsync(tripId, cancellationToken);
        if (trip is null)
        {
            return Results.StatusCode(StatusCodes.Status404NotFound);
        }

        return Results.Ok(new TripResponse(
            trip.TripId,
            trip.FlightNumber,
            trip.FlightDate,
            trip.Direction,
            trip.ScheduledFlightTime,
            trip.PickupTime,
            trip.ManualOverride,
            trip.Cancelled,
            trip.History.Select(entry => new HistoryItemResponse(
                entry.UpdateId,
                entry.At,
                entry.Change,
                entry.From,
                entry.To)).ToList()));
    }

    private static async Task<IResult> GetStale(
        string? asOf,
        ICrewPickupStore store,
        ConfiguredStaleWindow staleWindow,
        CancellationToken cancellationToken)
    {
        if (!InstantFormat.TryParseUtc(asOf, out DateTimeOffset instant))
        {
            return Results.StatusCode(StatusCodes.Status400BadRequest);
        }

        (IReadOnlyList<TripSeed> trips, IReadOnlyList<FlightMessage> messages) =
            await store.ReadStaleInputsAsync(cancellationToken);
        IReadOnlyList<StaleTrip> stale = FlightRules.FindStale(trips, messages, instant, staleWindow.Window);
        return Results.Ok(new StaleListResponse(
            instant,
            stale.Select(trip => new StaleItemResponse(
                trip.TripId,
                trip.FlightNumber,
                trip.FlightDate,
                trip.Direction,
                trip.PickupTime,
                trip.NewestUpdateAt,
                trip.Reason)).ToList()));
    }
}

public sealed record TripResponse(
    string TripId,
    string FlightNumber,
    DateOnly FlightDate,
    string Direction,
    DateTimeOffset ScheduledFlightTime,
    DateTimeOffset PickupTime,
    bool ManualOverride,
    bool Cancelled,
    IReadOnlyList<HistoryItemResponse> History);

public sealed record HistoryItemResponse(
    string UpdateId,
    DateTimeOffset At,
    string Change,
    HistoryValue From,
    HistoryValue To);

public sealed record StaleListResponse(DateTimeOffset AsOf, IReadOnlyList<StaleItemResponse> Trips);

public sealed record StaleItemResponse(
    string TripId,
    string FlightNumber,
    DateOnly FlightDate,
    string Direction,
    DateTimeOffset PickupTime,
    DateTimeOffset? NewestUpdateAt,
    string Reason);
