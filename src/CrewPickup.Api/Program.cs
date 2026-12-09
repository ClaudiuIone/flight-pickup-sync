using CrewPickup.Api;
using CrewPickup.Core;
using Microsoft.EntityFrameworkCore;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.Services.ConfigureHttpJsonOptions(options => CrewJson.Apply(options.SerializerOptions));

int? configuredWindowHours = builder.Configuration.GetValue<int?>("Stale:WindowHours");
int windowHours = configuredWindowHours ?? StaleWindow.DefaultHours;
if (windowHours < 1)
{
    throw new InvalidOperationException("Stale:WindowHours must be at least 1.");
}

builder.Services.AddSingleton(new ConfiguredStaleWindow(TimeSpan.FromHours(windowHours)));

string connectionString = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("ConnectionStrings:Postgres is missing.");
builder.Services.AddDbContext<CrewPickupDb>(options => options.UseNpgsql(connectionString));
builder.Services.AddScoped<ICrewPickupStore, EfCrewPickupStore>();
builder.Services.AddScoped<FlightUpdateService>();
builder.Services.AddCrewPickupSwagger();

WebApplication app = builder.Build();
app.UseCrewPickupSwagger();
if (!app.Configuration.GetValue("Data:SkipDatabase", false))
{
    await DatabaseStartup.ApplyAsync(app);
}

string webRoot = app.Environment.WebRootPath
    ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot");
bool servePage = File.Exists(Path.Combine(webRoot, "index.html"));
if (servePage)
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

CrewPickupEndpoints.Map(app);
app.Run();

public partial class Program;

public sealed record ConfiguredStaleWindow(TimeSpan Window);
