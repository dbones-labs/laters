using JasperFx;

namespace Laters.Tests.Infrastructure;

using JasperFx.Core;
using AspNet;
using Laters.Infrastructure.Telemetry;
using Laters.Configuration;
using Laters.Data.Marten;
using Marten;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Weasel.Core;
using Serilog;
using Serilog.Core.Enrichers;
using Serilog.Filters;
using Serilog.Sinks.OpenTelemetry;
using ServerProcessing;
using System.Diagnostics.Metrics;
using Marten.Linq.SqlGeneration.Filters;
using Microsoft.AspNetCore.Connections;

public class DefaultTestServer : IDisposable, IAsyncDisposable
{
    readonly Roles _role;
    readonly TestData _data;
   
    Action<IServiceCollection>? _configureServices;
    Action<StoreOptions>? _configureMarten;
    Action<WebHostBuilderContext, Setup> _defaultConfigureLaters;
    Action<WebHostBuilderContext, Setup> _configureLaters;
    Action<IApplicationBuilder>? _minimalApiConfigure;
    Action<IApplicationBuilder>? _configure;
    Func<IServiceProvider, Task>? _beforeStart;
    
    //TestServer? _testServer;
    WebApplication _server;
    bool _disposed;

    static Random _random = new();
    
    bool _useInProcessClient = false; 

    public DefaultTestServer(int port = 0, Roles role = Roles.All, TestData data = TestData.Clear)
    {
        _role = role;
        _data = data;
        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
        Port = port == 0 ? GetAvailablePort() : port;
        TestNumber = _random.Next(1, 999_999);

        _defaultConfigureLaters = (context, setup) =>
        {
            setup.ScanForJobHandlers();
            setup.Configuration.CheckDatabaseInSeconds = 1;
            setup.Configuration.CheckLeaderInSeconds = 1;
            setup.Configuration.Role = _role;
            setup.Configuration.WorkerEndpoint = $"http://localhost:{Port}/";
            setup.UseStorage<UseMarten>();
        };

        _configureLaters = _defaultConfigureLaters;

        _minimalApiConfigure = builder => { };

        _configure = app =>
        {
            app.UseLaters();
        };
    }

    static int GetAvailablePort()
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        return ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
    }

    public HttpClient Client { get; private set; }
    public int Port { get; init; }
    public string ConnectionString { get; private set; } = null!;

    public int TestNumber { get; init; }

    public TestMonitor Monitor { get; private set; }

    public LeaderContext Leader { get; private set; }


    public async Task InScope(Action<IAdvancedSchedule> action)
    {
        using var scope = _server.Services.CreateScope();
        using var documentSession = scope.ServiceProvider.GetRequiredService<IDocumentSession>();
        var schedule = scope.ServiceProvider.GetRequiredService<IAdvancedSchedule>();
        action(schedule);
        await documentSession.SaveChangesAsync();
    }

    public async Task InScope(Func<IAdvancedSchedule, Task> action)
    {
        using var scope = _server.Services.CreateScope();
        using var documentSession = scope.ServiceProvider.GetRequiredService<IDocumentSession>();
        var schedule = scope.ServiceProvider.GetRequiredService<IAdvancedSchedule>();
        await action(schedule);
        await documentSession.SaveChangesAsync();
    }

    public async Task InScope(Func<IServiceProvider, Task> action)
    {
        await using var scope = _server.Services.CreateAsyncScope();
        await action(scope.ServiceProvider);
    }


    /// <summary>
    /// call this to build the app and run it.
    /// </summary>
    public async Task Setup()
    {
        var builder = WebApplication.CreateBuilder();

        builder.Host.UseSerilog((context, config) =>
        {
            config
                .Enrich.FromLogContext()
                .Enrich.With(new PropertyEnricher("test_number", $"{TestNumber}"))
                .Enrich.With(new PropertyEnricher("service_name", "Laters"))
                .Filter.ByIncludingOnly(Matching.FromSource("Laters"))
                .WriteTo.OpenTelemetry(opt =>
                {
                    opt.IncludedData = IncludedData.SpanIdField |
                                       IncludedData.TraceIdField |
                                       IncludedData.TemplateBody;
                })
                .WriteTo.Console()
                .MinimumLevel.Debug();
        });

        builder.Services.AddOpenTelemetry()
            .WithMetrics(b => b.AddPrometheusExporter())
            .WithTracing(b =>
            {
                b.AddSource(Telemetry.Name);
                b.AddSource("Laters")
                    .ConfigureResource(r => r.AddService("Laters"))
                    .AddAspNetCoreInstrumentation()
                    .AddNpgsql()
                    .AddHttpClientInstrumentation()
                    .AddOtlpExporter();
            });

        builder.Services.AddMarten(config =>
        {
            var pgHost = Environment.GetEnvironmentVariable("PG_HOST");
            if (string.IsNullOrWhiteSpace(pgHost))
            {
                pgHost = "localhost";
            }
            Console.WriteLine($"PG_HOST: {pgHost}");

            var pgDatabase = Environment.GetEnvironmentVariable("PG_DATABASE");
            if (string.IsNullOrWhiteSpace(pgDatabase))
            {
                pgDatabase = "laters";
            }

            ConnectionString = $"host={pgHost};database={pgDatabase};password=ABC123!!;username=application";
            config.Connection(ConnectionString);

            config.AutoCreateSchemaObjects = AutoCreate.All;

            // config.Policies.ForAllDocuments(dm =>
            // {
            //     if (dm.IdType == typeof(string))
            //     {
            //         dm.IdStrategy = new StringIdGeneration();
            //     }
            // });

            config.Schema.Include<LatersRegistry>();

            config.DatabaseSchemaName = "thisisatest";
            _configureMarten?.Invoke(config);

            config.CreateDatabasesForTenants(tenant =>
            {
                tenant.MaintenanceDatabase(ConnectionString);
                tenant
                    .ForTenant()
                    .CheckAgainstPgDatabase()
                    .WithOwner("admin")
                    .WithEncoding("UTF-8")
                    .ConnectionLimit(-1)
                    .OnDatabaseCreated(_ => { }); ;
            });
        });

        //we need to clear the data before we setup laters
        if (_data == TestData.Clear)
        {
            builder.Services.AddHostedService<ResetDataService>();
        }

        builder.WebHost.ConfigureLaters((context, setup) =>
        {
            setup.Configuration.UseInProcessClient = _useInProcessClient;
            setup.Configuration.NumberOfProcessingThreads = 1;
            _configureLaters?.Invoke(context, setup);
        });

        //quick workaround, you can also the SessionFactory
        builder.Services.AddScoped<IDocumentSession>(services =>
            services.GetRequiredService<IDocumentStore>().DirtyTrackedSession());

        builder.Services.AddSingleton<TestMonitor>();
        builder.Services.AddControllersWithViews();
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen();


        builder.Services.AddLogging();

        _configureServices?.Invoke(builder.Services);

        builder.WebHost
            .UseUrls($"http://localhost:{Port}/");

        _server = builder.Build();

        //add some default middleware
        //_server.UseHttpLogging();
        _server.UseRouting();
        _server.UseDeveloperExceptionPage();
        _server.UseSwagger();
        _server.UseSwaggerUI();
        _server.UseOpenTelemetryPrometheusScrapingEndpoint();

        _configure?.Invoke(_server);
        _minimalApiConfigure?.Invoke(_server);

        // application code that runs after the host is built and before it starts (i.e. seeding in Program.cs)
        if (_beforeStart is not null)
        {
            await _beforeStart(_server.Services);
        }

        // Wait for hosted services, including Marten identity registration, before scheduling jobs.
        await _server.StartAsync();

        //_testServer = new TestServer(builder);

        Client = _server.Services.GetRequiredService<HttpClient>();

        //Client = _testServer.CreateClient();
        Monitor = _server.Services.GetRequiredService<TestMonitor>();

        Leader = _server.Services.GetRequiredService<LeaderContext>();
    }

    /// <summary>
    /// stop the host (the hosted services stop), without disposing it
    /// </summary>
    public async Task Stop()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await _server.StopAsync(timeout.Token);
    }

    public void SetInProcessClient()
    {
        _useInProcessClient = true;
    }
    
    public void OverrideServices(Action<IServiceCollection> configure)
    {
        _configureServices = configure;
    }

    public void ConfigureMarten(Action<StoreOptions> configure)
    {
        _configureMarten = configure;
    }

    public void OverrideBuilder(Action<IApplicationBuilder> configure)
    {
        _configure = configure;
    }

    public void MinimalApi(Action<IApplicationBuilder> configure)
    {
        _minimalApiConfigure = configure;
    }

    /// <summary>
    /// run code after the host has been built, but before it (and its hosted services) has started
    /// </summary>
    /// <param name="action">the code to run, with the root service provider</param>
    public void BeforeStart(Func<IServiceProvider, Task> action)
    {
        _beforeStart = action;
    }

    /// <summary>
    ///  override all the test defaults for laters
    /// </summary>
    /// <param name="configure"></param>
    public void OverrideLaters(Action<WebHostBuilderContext, Setup> configure)
    {
        _configureLaters = configure;
    }

    /// <summary>
    /// add more configuration for laters
    /// </summary>
    /// <param name="configure"></param>
    public void AdditionalOverrideLaters(Action<WebHostBuilderContext, Setup> configure)
    {
        _configureLaters = (context, setup) =>
        {
            _defaultConfigureLaters(context, setup);
            configure(context, setup);
        };
    }

    public void Dispose() => DisposeAsync().AsTask().GetAwaiter().GetResult();

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        if (_server is null) return;

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await _server.StopAsync(timeout.Token);
        }
        finally
        {
            await _server.DisposeAsync();
        }
    }

    #region DoNotUse

    public void ConfigureServices(IServiceCollection configure)
    {
    }

    public void Configure(IApplicationBuilder app)
    {
        //not in use.
    }

    #endregion

}

public enum TestData
{
    Clear,
    Keep
}
