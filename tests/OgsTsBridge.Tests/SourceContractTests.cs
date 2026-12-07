#nullable enable
using System.Linq;
using OgsTsBridge.Sources;
using Xunit;

namespace OgsTsBridge.Tests
{
public class SourceContractTests
{
    /// <summary>Every executable the watcher matches must have a Games
    /// entry — the GUI's game picker and active-game naming rely on it.</summary>
    [Fact]
    public void EveryWatchedProcessHasAGameEntry()
    {
        foreach (var source in SourceRegistry.All())
        {
            foreach (var process in source.ProcessNames)
            {
                Assert.True(source.Games.Any(g => g.ProcessName == process),
                    $"{source.Id}: process '{process}' has no Games entry");
            }
        }
    }

    /// <summary>A source is a format: a game that speaks a covered format
    /// joins that source's watch list instead of getting a second source,
    /// so no executable may be claimed twice (auto mode would otherwise
    /// pick whichever source happens to be listed first).</summary>
    [Fact]
    public void EveryProcessBelongsToExactlyOneSource()
    {
        var dupes = SourceRegistry.All()
            .SelectMany(s => s.ProcessNames.Select(p => (source: s.Id, process: p.ToLowerInvariant())))
            .GroupBy(x => x.process)
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key}: {string.Join(", ", g.Select(x => x.source))}")
            .ToList();
        Assert.True(dupes.Count == 0, "processes claimed by several sources: " + string.Join("; ", dupes));
    }

    [Fact]
    public void SourceIdsAreUnique()
    {
        var ids = SourceRegistry.All().Select(s => s.Id.ToLowerInvariant()).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    static readonly string[] StandardUnits =
    {
        "m", "m/s", "m/s2", "rad", "rad/s", "rad/s2", "s", "Hz", "kg", "kg/s", "kg*m2",
        "m3", "m3/s", "N", "Nm", "Ns", "Pa", "J", "W", "V", "A", "degC", "rpm", "",
    };

    static System.Collections.Generic.IEnumerable<(string Source, string Name, string Unit)> DeclaredChannels()
    {
        foreach (var source in SourceRegistry.All())
        {
            var (capture, session) = SourceTestKit.Start(source);
            using (session)
                foreach (var channel in SentFrames.Channels(capture.Sent).ToList())
                    yield return (source.Id, channel.Name, channel.Unit);
        }
    }

    [Fact]
    public void EveryDeclaredUnitIsInTheStandard()
    {
        var wrong = DeclaredChannels().Where(c => !StandardUnits.Contains(c.Unit))
            .Select(c => $"{c.Source}: {c.Name} [{c.Unit}]").ToList();
        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
    }

    [Fact]
    public void RepeatedPartsCountFromOne()
    {
        var wrong = DeclaredChannels().Where(c => c.Name.Contains("[0]"))
            .Select(c => $"{c.Source}: {c.Name}").ToList();
        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
    }

    [Fact]
    public void PositionIsDeclaredUnmeasuredUntilASourceSendsOne()
    {
        var capture = new SourceTestKit.Capture();
        using var session = capture.MakeSession("pose");
        session.DeclareObject("car", Ogs.Telemetry.Schema.ObjectType.Vehicle);
        var now = SourceTestKit.Now();
        session.Start(now);

        session.SetPose(null, System.Numerics.Quaternion.Identity);
        session.Tick(now + 0.01);
        Assert.True(capture.Discovery().Objects[0].PositionUnmeasured);

        var before = session.Generation;
        session.SetPose(System.Numerics.Vector3.One, System.Numerics.Quaternion.Identity);
        session.Tick(now + 0.02);
        Assert.False(capture.Discovery().Objects[0].PositionUnmeasured);
        Assert.Equal(before + 1, session.Generation);

        session.SetPose(null, System.Numerics.Quaternion.Identity);
        session.Tick(now + 0.03);
        Assert.False(capture.Discovery().Objects[0].PositionUnmeasured);
        Assert.Equal(before + 1, session.Generation);
    }

    /// <summary>The GUI dropdown is game-per-item; display names must be
    /// unique so type-ahead resolves to exactly one game.</summary>
    [Fact]
    public void GameDisplayNamesAreUnique()
    {
        var all = SourceRegistry.All().SelectMany(s => s.Games).ToList();
        Assert.Equal(all.Count, all.Select(g => g.DisplayName).Distinct().Count());
    }
}
}
