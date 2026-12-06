using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CrewPickup.Api;

public sealed class CrewPickupDb(DbContextOptions<CrewPickupDb> options) : DbContext(options)
{
    public DbSet<TripRow> Trips => Set<TripRow>();

    public DbSet<FlightRow> Flights => Set<FlightRow>();

    public DbSet<FlightMessageRow> FlightMessages => Set<FlightMessageRow>();

    public DbSet<TripHistoryRow> TripHistory => Set<TripHistoryRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        EntityTypeBuilder<TripRow> trip = modelBuilder.Entity<TripRow>();
        trip.ToTable("trips");
        trip.HasKey(row => row.TripId);
        trip.Property(row => row.TripId).HasColumnName("trip_id").HasColumnType("text");
        trip.Property(row => row.FlightNumber).HasColumnName("flight_number").HasColumnType("text").IsRequired();
        trip.Property(row => row.FlightDate).HasColumnName("flight_date").HasColumnType("date");
        trip.Property(row => row.Direction).HasColumnName("direction").HasColumnType("text").IsRequired();
        trip.Property(row => row.ScheduledFlightTime).HasColumnName("scheduled_flight_time").HasColumnType("timestamptz");
        trip.Property(row => row.BookedPickupTime).HasColumnName("booked_pickup_time").HasColumnType("timestamptz");
        trip.Property(row => row.PickupTime).HasColumnName("pickup_time").HasColumnType("timestamptz");
        trip.Property(row => row.ManualOverride).HasColumnName("manual_override");
        trip.Property(row => row.Cancelled).HasColumnName("cancelled");
        trip.Property(row => row.Market).HasColumnName("market").HasColumnType("text");
        trip.Property(row => row.Airport).HasColumnName("airport").HasColumnType("text");
        trip.Property(row => row.Hotel).HasColumnName("hotel").HasColumnType("text");
        trip.Property(row => row.CrewCount).HasColumnName("crew_count");

        EntityTypeBuilder<FlightRow> flight = modelBuilder.Entity<FlightRow>();
        flight.ToTable("flights");
        flight.HasKey(row => new { row.FlightNumber, row.FlightDate });
        flight.Property(row => row.FlightNumber).HasColumnName("flight_number").HasColumnType("text");
        flight.Property(row => row.FlightDate).HasColumnName("flight_date").HasColumnType("date");
        flight.Property(row => row.Watermark).HasColumnName("watermark").HasColumnType("timestamptz");

        EntityTypeBuilder<FlightMessageRow> message = modelBuilder.Entity<FlightMessageRow>();
        message.ToTable("flight_messages");
        message.HasKey(row => row.UpdateId);
        message.Property(row => row.UpdateId).HasColumnName("update_id").HasColumnType("text");
        message.Property(row => row.FlightNumber).HasColumnName("flight_number").HasColumnType("text").IsRequired();
        message.Property(row => row.FlightDate).HasColumnName("flight_date").HasColumnType("date");
        message.Property(row => row.Status).HasColumnName("status").HasColumnType("text").IsRequired();
        message.Property(row => row.ScheduledDeparture).HasColumnName("scheduled_departure").HasColumnType("timestamptz");
        message.Property(row => row.ScheduledArrival).HasColumnName("scheduled_arrival").HasColumnType("timestamptz");
        message.Property(row => row.EstimatedDeparture).HasColumnName("estimated_departure").HasColumnType("timestamptz");
        message.Property(row => row.EstimatedArrival).HasColumnName("estimated_arrival").HasColumnType("timestamptz");
        message.Property(row => row.SourceTimestamp).HasColumnName("source_timestamp").HasColumnType("timestamptz");
        message.Property(row => row.ReceivedOrder).HasColumnName("received_order").UseIdentityByDefaultColumn();
        message.Property(row => row.Outcome).HasColumnName("outcome").HasColumnType("text").IsRequired();

        EntityTypeBuilder<TripHistoryRow> history = modelBuilder.Entity<TripHistoryRow>();
        history.ToTable("trip_history");
        history.HasKey(row => row.Id);
        history.Property(row => row.Id).HasColumnName("id").UseIdentityByDefaultColumn();
        history.Property(row => row.TripId).HasColumnName("trip_id").HasColumnType("text").IsRequired();
        history.Property(row => row.UpdateId).HasColumnName("update_id").HasColumnType("text").IsRequired();
        history.Property(row => row.At).HasColumnName("at").HasColumnType("timestamptz");
        history.Property(row => row.Change).HasColumnName("change").HasColumnType("text").IsRequired();
        history.Property(row => row.FromValue).HasColumnName("from_value").HasColumnType("text").IsRequired();
        history.Property(row => row.ToValue).HasColumnName("to_value").HasColumnType("text").IsRequired();
    }
}

public sealed class CrewPickupDbFactory : IDesignTimeDbContextFactory<CrewPickupDb>
{
    public CrewPickupDb CreateDbContext(string[] args)
    {
        DbContextOptions<CrewPickupDb> options = new DbContextOptionsBuilder<CrewPickupDb>()
            .UseNpgsql("Host=localhost;Port=5432;Database=crewpickup;Username=crewpickup;Password=crewpickup")
            .Options;
        return new CrewPickupDb(options);
    }
}
