using CounterStrikeSharp.API.Core.Logging;
using Microsoft.Extensions.Logging;

namespace RconixAgent.Tests.Support;

/// <summary>
/// Tests that use CounterStrikeSharp's AdminManager, which keeps the admin data of all players in static state;
/// they must not run in parallel with each other.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class AdminManagerCollection : ICollectionFixture<CoreLoggingFixture>
{
    public const string Name = "AdminManager";
}

/// <summary>
/// Sets up CounterStrikeSharp's core logging, as the server does on startup; AdminManager creates its logger from it.
/// </summary>
public sealed class CoreLoggingFixture
{
    public CoreLoggingFixture()
    {
        if (CoreLogging.Factory == null)
        {
            string logDirectory = Path.Combine(Path.GetTempPath(), "RconixAgent.Tests");
            using ILoggerFactory factory = LoggerFactory.Create(builder => builder.AddCoreLogging(logDirectory));
        }
    }
}
