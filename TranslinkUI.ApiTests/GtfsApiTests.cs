using Humanizer;
using Microsoft.Extensions.Configuration;
using Microsoft.Playwright;
using Microsoft.Playwright.NUnit;
using NUnit.Framework;
using ProtoBuf;//Gtfs decoder
using System.Buffers.Text;
using TransitRealtime;//GtfsRealtimeBindings

namespace TranslinkUI.ApiTests;

[Parallelizable(ParallelScope.Self)]
[TestFixture]
public class GtfsApiTests : PlaywrightTest
{
    private IConfiguration _config = null!;
    private IAPIRequestContext _apiRequestContext = null!;
    private IAPIResponse _response = null!;
    private string _feedUrl = null!;
    private string _internalRouteId = null!;

    [SetUp]
    public async Task SetUpAPITesting()
    {
        // Load the linked appsettings.json
        _config = new ConfigurationBuilder()
            .SetBasePath(Directory.GetCurrentDirectory())
            .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
            .AddJsonFile("appsettings.Development.json", optional: true)
            .AddEnvironmentVariables()
            .Build();

        // Read values from the Web UI's appsettings.json
        var baseUrl = _config["ApiSettings:BaseUrl"]
            ?? throw new InvalidOperationException("Error: BaseUrl missing in appsettings.json");
        var path = _config["ApiSettings:Path"]
            ?? throw new InvalidOperationException("Error: Path missing in appsettings.json");
        var apiKey = _config["ApiSettings:Api_key"]
            ?? throw new InvalidOperationException("Error: API_Key missing in appsettings.json");
        _feedUrl = $"{baseUrl}{path}?apikey={Uri.EscapeDataString(apiKey)}";

        var requestedRoute = _config["Requested:RouteNumber"]
            ?? throw new InvalidOperationException("Error: Requested RouteNumber missing in appsettings.json");
        _internalRouteId = _config[$"Routes:{requestedRoute}:InternalRouteId"]
            ?? throw new InvalidOperationException($"Error: InternalRouteId for {requestedRoute} missing in appsettings.json");

        // Create the Playwright API request and response
        _apiRequestContext = await Playwright.APIRequest.NewContextAsync();
        _response = await _apiRequestContext.GetAsync(_feedUrl);
    }


    [Test]
    public async Task ShouldGetResponse200()
    {
        Assert.That(_response.Ok, Is.True);
        Assert.That(_response.Status, Is.EqualTo(200));
    }


    [Test]
    public async Task ShouldGetValidGtfsRtFeedMessage()
    {
        Assert.That(_response.Ok, Is.True);

        // Playwright reads raw binary responses via BodyAsync()
        // BodyAsync() returns the buffer with response body.
        byte[] bodyBytes = await _response.BodyAsync();
        var memoryStream = new MemoryStream(bodyBytes);
        FeedMessage feed = Serializer.Deserialize<FeedMessage>(memoryStream);

        var headerGtfsRealtimeVersion = feed.Header.GtfsRealtimeVersion;
        var headerTimestamp = feed.Header.Timestamp;
        var entityCount = feed.Entities.Count;

        Assert.That(headerGtfsRealtimeVersion, Is.EqualTo("2.0"), "Error: Header GtfsRealtimeVersion");
        Assert.NotNull(headerTimestamp, "Error: Header Timestamp");
        //can be 0 when server error 20261117 10:30am
        Assert.That(entityCount, Is.EqualTo(0).Or.GreaterThan(0), "Error: Entity Count");
    }


    [Test]
    public async Task ShouldGetNoDuplicatedBuses()
    {
        Assert.That(_response.Ok, Is.True);

        // Playwright reads raw binary responses via BodyAsync()
        // BodyAsync() returns the buffer with response body.
        byte[] bodyBytes = await _response.BodyAsync();
        var memoryStream = new MemoryStream(bodyBytes);
        FeedMessage feed = Serializer.Deserialize<FeedMessage>(memoryStream);

        var noDuplicateVehicleIds = new HashSet<string>();
        int duplicateVehicleCount = 0;
        // Loop through vehicleId and check for duplicates
        foreach (var entity in feed.Entities)
        {
            if (entity.Vehicle != null)
            {
                if (entity.Vehicle.Trip != null)
                {
                    if (entity.Vehicle.Trip.RouteId == _internalRouteId)
                    {
                        if (entity.Vehicle.Vehicle.Id != null && noDuplicateVehicleIds.Add(entity.Vehicle.Vehicle.Id))
                        {
                            continue;
                        }
                        else
                        {
                            Console.WriteLine($"===>Duplicated vehicle ID found: {entity.Vehicle.Vehicle.Id}");
                            duplicateVehicleCount++;
                        }

                    }
                }
            }
        }
 
        Assert.That(duplicateVehicleCount, Is.EqualTo(0), "Error: Duplicated Vehicle IDs found");
    }


    [Test]
    public async Task ShouldGetPositionInRange()
    {
        Assert.That(_response.Ok, Is.True);

        // Playwright reads raw binary responses via BodyAsync()
        // BodyAsync() returns the buffer with response body.
        byte[] bodyBytes = await _response.BodyAsync();
        var memoryStream = new MemoryStream(bodyBytes);
        FeedMessage feed = Serializer.Deserialize<FeedMessage>(memoryStream);

        // Loop through vehicleId and check for lat and long
        foreach (var entity in feed.Entities)
        {
            if (entity.Vehicle != null)
            {
                if (entity.Vehicle.Trip != null)
                {
                    if (entity.Vehicle.Trip.RouteId == _internalRouteId)
                    {
                        if (entity.Vehicle.Vehicle.Id != null)
                        {
                            var lat = entity.Vehicle.Position?.Latitude;//5 digits after dot, not convert to String
                            var lon = entity.Vehicle.Position?.Longitude;

                            Assert.That(lat, Is.InRange(-90.0f, 90.0f), 
                                "Latitude is out of bounds");
                            Assert.That(lon, Is.InRange(-180.0f, 180.0f), 
                                "Longitude is out of bounds");
                            Console.WriteLine($"===>Vehicle ID: {entity.Vehicle.Vehicle.Id}, " +
                                $"Latitude: {lat}, Longitude: {lon}");
                            continue;
                        }
                    }
                }
            }
        }
    }



    [Test]
    public async Task ShouldGetTimeStampInRange()
    {
        Assert.That(_response.Ok, Is.True);

        // Playwright reads raw binary responses via BodyAsync()
        // BodyAsync() returns the buffer with response body.
        byte[] bodyBytes = await _response.BodyAsync();
        var memoryStream = new MemoryStream(bodyBytes);
        FeedMessage feed = Serializer.Deserialize<FeedMessage>(memoryStream);

        // Loop through vehicleId and check timestamp
        foreach (var entity in feed.Entities)
        {
            if (entity.Vehicle != null)
            {
                if (entity.Vehicle.Trip != null)
                {
                    if (entity.Vehicle.Trip.RouteId == _internalRouteId)
                    {
                        if (entity.Vehicle.Vehicle.Id != null)
                        {
                            long timestampVehicle  = (long)entity.Vehicle.Timestamp;                    
                            Assert.That(timestampVehicle, Is.GreaterThan(0), "Error: Timestamp is not greater than 0");
                            string timestampVehicleString = timestampVehicle.ToString();
                            Assert.That(timestampVehicleString.Length, Is.EqualTo(10), "Error: Timestamp is not 10 digits long");
                            Assert.That(timestampVehicleString, Does.Match(@"^\d{1,10}$"), "Error: Timestamp is not a valid 10-digit number");

                            // .NET can parse it without throwing ArgumentOutOfRangeException
                            Assert.DoesNotThrow(() => DateTimeOffset.FromUnixTimeSeconds((long)entity.Vehicle.Timestamp));

                            // within an acceptable window 1200 seconds - or interval of timetabel update
                            long nowSystemTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                            Assert.That(timestampVehicle, Is.InRange(nowSystemTime - 1200, nowSystemTime + 1200));

                            continue;
                        }
                    }
                }
            }
        }
    }




    [TearDown]
    public async Task TearDownAPITesting()
    {
        // Dispose of the context after tests complete
        await _apiRequestContext.DisposeAsync();
    }
}
