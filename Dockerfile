FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/CrewPickup.Core/CrewPickup.Core.csproj src/CrewPickup.Core/
COPY src/CrewPickup.Api/CrewPickup.Api.csproj src/CrewPickup.Api/
RUN dotnet restore src/CrewPickup.Api/CrewPickup.Api.csproj
COPY src/CrewPickup.Core/ src/CrewPickup.Core/
COPY src/CrewPickup.Api/ src/CrewPickup.Api/
RUN dotnet publish src/CrewPickup.Api/CrewPickup.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app/publish .
COPY assignment/trips.json assignment/trips.json
ENV ASPNETCORE_URLS=http://+:8080
ENV Data__TripsPath=/app/assignment/trips.json
EXPOSE 8080
ENTRYPOINT ["dotnet", "CrewPickup.Api.dll"]
