using DriverSuite.Core.Backup;

namespace DriverSuite.Core.Tests;

public class BackupInventoryTests
{
    [Fact]
    public void SummarizeCountsIntactDamagedAndNetwork()
    {
        var now = DateTimeOffset.Now;
        var entries = new List<BackupEntry>
        {
            new("/a", BackupKind.Full, now.AddDays(-2), 10, true, null),
            new("/b", BackupKind.NetworkEmergency, now, 3, true, null),
            new("/c", BackupKind.Full, now.AddDays(-5), 8, false, "Prüfsumme stimmt nicht"),
        };

        var s = BackupInventory.Summarize(entries);
        Assert.Equal(3, s.BackupCount);
        Assert.Equal(2, s.IntactCount);
        Assert.Equal(1, s.DamagedCount);
        Assert.True(s.HasNetworkEmergency);
        Assert.True(s.Any);
        Assert.Equal(now.LocalDateTime, s.NewestBackup);
    }

    [Fact]
    public void SummarizeWithoutIntactNetworkHasNoEmergency()
    {
        var entries = new List<BackupEntry>
        {
            new("/c", BackupKind.NetworkEmergency, DateTimeOffset.Now, 3, false, "defekt"),
        };
        var s = BackupInventory.Summarize(entries);
        Assert.False(s.HasNetworkEmergency);
        Assert.Equal(1, s.DamagedCount);
    }

    [Fact]
    public void EmptyInventoryIsNone()
    {
        var s = BackupInventory.Summarize([]);
        Assert.False(s.Any);
        Assert.Null(s.NewestBackup);
    }
}
