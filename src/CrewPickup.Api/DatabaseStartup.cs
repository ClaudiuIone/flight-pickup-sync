using System.Net.Sockets;
using CrewPickup.Core;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CrewPickup.Api;

public static class DatabaseStartup
{
    public static async Task ApplyAsync(WebApplication app, CancellationToken cancellationToken = default)
    {
        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        CrewPickupDb db = scope.ServiceProvider.GetRequiredService<CrewPickupDb>();
        ILogger logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("CrewPickup");
        string path = DataFiles.Resolve(
            app.Configuration["Data:TripsPath"] ?? "assignment/trips.json",
            app.Environment.ContentRootPath);

        Exception? last = null;
        for (int attempt = 1; attempt <= 10; attempt++)
        {
            try
            {
                await db.Database.MigrateAsync(cancellationToken);
                await SeedAsync(db, path, logger, cancellationToken);
                return;
            }
            catch (Exception exception) when (attempt < 10 && IsConnectionFailure(exception))
            {
                last = exception;
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
        }

        throw last ?? new InvalidOperationException("The database didn't accept a connection.");
    }

    private static async Task SeedAsync(
        CrewPickupDb db,
        string path,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        if (await db.Trips.AnyAsync(cancellationToken))
        {
            return;
        }

        IReadOnlyList<TripLoad> loads = TripFile.Load(path);
        await using Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction =
            await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            db.Trips.AddRange(loads.Select(TripRow.FromLoad));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            logger.LogInformation("Loaded {Count} trips.", loads.Count);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
        }
    }

    private static bool IsConnectionFailure(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is NpgsqlException or TimeoutException or SocketException)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}
