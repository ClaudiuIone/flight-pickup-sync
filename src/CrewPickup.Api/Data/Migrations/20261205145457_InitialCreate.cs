using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CrewPickup.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "flight_messages",
                columns: table => new
                {
                    update_id = table.Column<string>(type: "text", nullable: false),
                    flight_number = table.Column<string>(type: "text", nullable: false),
                    flight_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    scheduled_departure = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    scheduled_arrival = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    estimated_departure = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    estimated_arrival = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    source_timestamp = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    received_order = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    outcome = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_flight_messages", x => x.update_id);
                });

            migrationBuilder.CreateTable(
                name: "flights",
                columns: table => new
                {
                    flight_number = table.Column<string>(type: "text", nullable: false),
                    flight_date = table.Column<DateOnly>(type: "date", nullable: false),
                    watermark = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_flights", x => new { x.flight_number, x.flight_date });
                });

            migrationBuilder.CreateTable(
                name: "trip_history",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    trip_id = table.Column<string>(type: "text", nullable: false),
                    update_id = table.Column<string>(type: "text", nullable: false),
                    at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    change = table.Column<string>(type: "text", nullable: false),
                    from_value = table.Column<string>(type: "text", nullable: false),
                    to_value = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_trip_history", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "trips",
                columns: table => new
                {
                    trip_id = table.Column<string>(type: "text", nullable: false),
                    flight_number = table.Column<string>(type: "text", nullable: false),
                    flight_date = table.Column<DateOnly>(type: "date", nullable: false),
                    direction = table.Column<string>(type: "text", nullable: false),
                    scheduled_flight_time = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    booked_pickup_time = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    pickup_time = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    manual_override = table.Column<bool>(type: "boolean", nullable: false),
                    cancelled = table.Column<bool>(type: "boolean", nullable: false),
                    market = table.Column<string>(type: "text", nullable: true),
                    airport = table.Column<string>(type: "text", nullable: true),
                    hotel = table.Column<string>(type: "text", nullable: true),
                    crew_count = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_trips", x => x.trip_id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "flight_messages");

            migrationBuilder.DropTable(
                name: "flights");

            migrationBuilder.DropTable(
                name: "trip_history");

            migrationBuilder.DropTable(
                name: "trips");
        }
    }
}
