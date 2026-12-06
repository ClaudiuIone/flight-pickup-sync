using System.ComponentModel.DataAnnotations;
using System.Text.Json.Nodes;
using CrewPickup.Core;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace CrewPickup.Api;

public static class CrewPickupSwagger
{
    public static IServiceCollection AddCrewPickupSwagger(this IServiceCollection services)
    {
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(options =>
        {
            options.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = "CrewPickup",
                Version = "v1",
                Description =
                    "Stores a pickup time for each crew trip and moves that time when newer flight news arrives. " +
                    "Airport to hotel: estimated arrival plus 15 minutes. " +
                    "Hotel to airport: estimated departure minus 90 minutes. " +
                    "Posting the same updateId again doesn't change the stored pickup. An older sourceTimestamp is ignored.",
            });
            options.SchemaFilter<HistoryValueSchemaFilter>();
            options.OperationFilter<CrewPickupExampleFilter>();
        });
        return services;
    }

    public static WebApplication UseCrewPickupSwagger(this WebApplication app)
    {
        app.UseSwagger();
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/swagger/v1/swagger.json", "CrewPickup");
            options.DocumentTitle = "CrewPickup";
            options.EnableTryItOutByDefault();
            options.DisplayRequestDuration();
            options.EnableDeepLinking();
            options.DefaultModelsExpandDepth(2);
        });
        return app;
    }
}

public sealed class FlightUpdateDocument
{
    [Required]
    public string UpdateId { get; set; } = "";

    [Required]
    public string FlightNumber { get; set; } = "";

    /// <summary>Calendar date, yyyy-MM-dd. The service matches this date together with the flight number.</summary>
    [Required]
    public string FlightDate { get; set; } = "";

    /// <summary>SCHEDULED, DELAYED, or CANCELLED.</summary>
    [Required]
    public string Status { get; set; } = "";

    [Required]
    public string ScheduledDeparture { get; set; } = "";

    [Required]
    public string ScheduledArrival { get; set; } = "";

    /// <summary>SCHEDULED and DELAYED must include this time. CANCELLED leaves it empty.</summary>
    public string? EstimatedDeparture { get; set; }

    /// <summary>SCHEDULED and DELAYED must include this time. CANCELLED leaves it empty.</summary>
    public string? EstimatedArrival { get; set; }

    [Required]
    public string SourceTimestamp { get; set; } = "";
}

public sealed class HistoryValueSchemaFilter : ISchemaFilter
{
    public void Apply(IOpenApiSchema schema, SchemaFilterContext context)
    {
        if (context.Type != typeof(HistoryValue) || schema is not OpenApiSchema openApi)
        {
            return;
        }

        openApi.Type = null;
        openApi.AnyOf =
        [
            new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Format = "date-time",
                Description = "A UTC instant, used for a pickup change or a manual skip.",
            },
            new OpenApiSchema
            {
                Type = JsonSchemaType.Boolean,
                Description = "True or false, used when the change is cancelled.",
            },
        ];
        openApi.Description = "A UTC instant, or a boolean when the history row records cancellation.";
    }
}

public sealed class CrewPickupExampleFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        string path = context.ApiDescription.RelativePath ?? "";
        if (path == "webhooks/flight-update" && operation.RequestBody?.Content is not null
            && operation.RequestBody.Content.TryGetValue("application/json", out IOpenApiMediaType? request)
            && request is OpenApiMediaType requestMedia)
        {
            requestMedia.Example = JsonNode.Parse(
                """
                {
                  "updateId": "U0004",
                  "flightNumber": "OO3245",
                  "flightDate": "2027-01-14",
                  "status": "DELAYED",
                  "scheduledDeparture": "2027-01-14T15:10:00Z",
                  "scheduledArrival": "2027-01-14T17:50:00Z",
                  "estimatedDeparture": "2027-01-14T15:30:00Z",
                  "estimatedArrival": "2027-01-14T18:10:00Z",
                  "sourceTimestamp": "2027-01-14T04:39:00Z"
                }
                """);
        }

        if (path == "trips/{tripId}" && operation.Responses?.TryGetValue("200", out IOpenApiResponse? trip) == true
            && trip.Content?.TryGetValue("application/json", out IOpenApiMediaType? tripBody) == true
            && tripBody is OpenApiMediaType tripMedia && trip is OpenApiResponse tripResponse)
        {
            tripMedia.Example = JsonNode.Parse(
                """
                {
                  "tripId": "T1001",
                  "flightNumber": "OO3245",
                  "flightDate": "2027-01-14",
                  "direction": "AIRPORT_TO_HOTEL",
                  "scheduledFlightTime": "2027-01-14T17:50:00Z",
                  "pickupTime": "2027-01-14T18:25:00Z",
                  "manualOverride": false,
                  "cancelled": false,
                  "history": [
                    {
                      "updateId": "U0004",
                      "at": "2027-01-14T04:39:00Z",
                      "change": "pickupTime",
                      "from": "2027-01-14T18:05:00Z",
                      "to": "2027-01-14T18:25:00Z"
                    }
                  ]
                }
                """);
        }

        if (path == "trips/stale" && operation.Responses?.TryGetValue("200", out IOpenApiResponse? stale) == true
            && stale.Content?.TryGetValue("application/json", out IOpenApiMediaType? staleBody) == true
            && staleBody is OpenApiMediaType staleMedia && stale is OpenApiResponse staleResponse)
        {
            staleMedia.Example = JsonNode.Parse(
                """
                {
                  "asOf": "2027-01-14T20:00:00Z",
                  "trips": [
                    {
                      "tripId": "T1012",
                      "flightNumber": "OO5107",
                      "flightDate": "2027-01-14",
                      "direction": "HOTEL_TO_AIRPORT",
                      "pickupTime": "2027-01-14T21:30:00Z",
                      "newestUpdateAt": "2027-01-14T04:32:00Z",
                      "reason": "update_older_than_6_hours"
                    }
                  ]
                }
                """);
        }
    }
}
