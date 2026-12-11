---
outline: deep
---

# Marten

> [!IMPORTANT]
> in version 3.x of laters we reference Marten 9.x which required us to implement 
> a new way to achieve the ID's, this is a workaround, and will be address when a public api
> is established (ensure you test how ids are created on startup, the workaround we have in place
> modifies the IDocumentStore on startup).
>
> Laters assigns the job id when the job is created, so scheduling a job before the host has started does not depend on this workaround. The registration at start-up only applies to root document mappings using the Laters id strategy, it leaves the application's other mappings (including sub classes) as Marten configured them.

`Postgres` is supported out of the box with `Marten`, we have written a provider to make it work with `Laters`

## Configuration

### Nuget

You can add this support via Nuget

```sh
dotnet add package Laters.Data.Marten
```

### HostBuilder - Marten

- 1️⃣ - `LatersRegistry` will inform Maren of the Schema we require for Laters to work (based on our [model](../overview/model.md))
- 2️⃣ - we require `DirtyTracking`, and optionally we support 2 connection strings if you want to provide support for `IQuerySession` (this can improve the performance of your architecture)

```csharp
builder.WebHost.ConfigureServices((context, collection) =>
{
    //lets setup the database
    AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
    collection.AddMarten(config =>
    {
        //configure marten
        //....

        // 1️⃣  
        config.Schema.Include<LatersRegistry>();

    });

    // 2️⃣
    collection.AddScoped<IDocumentSession>(services =>
        services.GetRequiredService<IDocumentStore>().DirtyTrackedSession());
});
```

### HostBuilder - Laters

- 1️⃣ - pass in `UseMarten` to the `UseStorage` method, and this will set-up the storage

```csharp
builder.WebHost.ConfigureLaters((context, setup) =>
{
    //configure Laters
    //...

    // 1️⃣
    setup.UseStorage<UseMarten>(); 
});
```


