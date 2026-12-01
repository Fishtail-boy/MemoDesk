using MemoDesk.Core.Capturing;
using MemoDesk.Core.Domain;
using MemoDesk.Infrastructure.Storage;
using MemoDesk.Infrastructure.Storage.Migrations;

namespace MemoDesk.Infrastructure.Tests;

public sealed class SqliteDigitalAssetStoreTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompetingWrites_CommitOnlyOneChangeFromTheSameSnapshot(bool deleteInsteadOfRenew)
    {
        using var db = new TempDatabase();
        new MigrationRunner(db.Factory).Migrate();
        var store = new SqliteDigitalAssetStore(db.Factory);
        var initial = new DigitalAsset(Guid.NewGuid(), "会员", "订阅", null, "", null, null);
        store.Add(initial);
        var readerA = new SqliteDigitalAssetStore(db.Factory);
        var readerB = new SqliteDigitalAssetStore(db.Factory);
        var first = Assert.Single(readerA.List());
        var second = Assert.Single(readerB.List());
        var renewal = first with { ExpirationDate = new DateOnly(2028, 2, 29) };
        var edit = second with { Link = new Uri("https://example.invalid/member#account") };
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var renewTask = Task.Run(async () =>
        {
            await start.Task;
            return readerA.Update(renewal, first);
        });
        var competingTask = Task.Run(async () =>
        {
            await start.Task;
            return deleteInsteadOfRenew ? readerB.Delete(second) : readerB.Update(edit, second);
        });
        start.SetResult();
        await Task.WhenAll(renewTask, competingTask);
        var renewed = await renewTask;
        Assert.NotEqual(renewed, await competingTask);
        if (!renewed && deleteInsteadOfRenew)
        {
            Assert.Empty(store.List());
            Assert.False(readerA.Update(renewal, first));
        }
        else
        {
            var latest = Assert.Single(store.List());
            Assert.Equal(renewed ? renewal : edit, latest);
            Assert.False(store.Delete(initial));
            Assert.True(store.Update(latest with { Description = "核对后保存" }, latest));
            Assert.Equal("核对后保存", Assert.Single(store.List()).Description);
        }
    }

    [Fact]
    public void BackupAfterRenewal_RestoresEditableAssetAtExportTime()
    {
        using var live = new TempDatabase();
        using var restored = new TempDatabase();
        new MigrationRunner(live.Factory).Migrate();
        var store = new SqliteDigitalAssetStore(live.Factory);
        var original = new DigitalAsset(Guid.NewGuid(), "续费测试", "服务器", null, "", null, null);
        store.Add(original);
        var renewed = original with { Link = new Uri("https://example.invalid/console#billing"),
            Description = "已续费\n下次核对账单", ExpirationDate = new DateOnly(2028, 2, 29), ExpirationTime = new TimeOnly(0, 0, 15) };
        Assert.True(store.Update(renewed, original));
        var path = Path.Combine(live.RootDirectory, "renewed.memobak");
        new DatabaseBackupService(live.Factory, TimeProvider.System).Export(path);
        Assert.True(store.Delete(renewed));

        File.Copy(path, restored.DatabasePath);
        new MigrationRunner(restored.Factory).Migrate();
        var restoredStore = new SqliteDigitalAssetStore(restored.Factory);
        var recovered = Assert.Single(restoredStore.List());
        Assert.Equal(renewed, recovered);
        Assert.Equal(renewed.Link.AbsoluteUri, recovered.Link?.AbsoluteUri);
        Assert.True(restoredStore.Update(recovered with { ExpirationTime = null }, recovered));
        Assert.Null(Assert.Single(restoredStore.List()).ExpirationTime);
        Assert.Empty(store.List());
    }

    [Fact]
    public void UpgradeAndManageAssets_PreservesExistingDataAndPersistsChanges()
    {
        using var db = new TempDatabase();
        new MigrationRunner(db.Factory, MigrationsCatalog.All.Where(m => m.Version <= 11).ToArray()).Migrate();
        var captures = new SqliteCaptureRepository(db.Factory);
        var oldCapture = new Capture(Guid.NewGuid(), "已有备忘", TestDatabase.Now, "Asia/Shanghai",
            CaptureParseStatus.Pending, null, TestDatabase.Now);
        captures.Add(oldCapture);

        new MigrationRunner(db.Factory).Migrate();
        Assert.Equal(oldCapture, captures.GetById(oldCapture.Id));
        var store = new SqliteDigitalAssetStore(db.Factory);
        Assert.Empty(store.List());

        var date = new DateOnly(2026, 12, 3);
        var server = new DigitalAsset(Guid.NewGuid(), "云服务器", "服务器", new Uri("https://example.com/console"),
            "续费前检查规格\n生产环境", date, new TimeOnly(8, 30, 15));
        var domain = new DigitalAsset(Guid.NewGuid(), "个人域名", "域名", null, "", date, null);
        var membership = new DigitalAsset(Guid.NewGuid(), "网盘会员", "账号会员", null, "", null, null);

        store.Add(membership);
        store.Add(domain);
        store.Add(server);
        Assert.Equal(new[] { server, domain, membership }, new SqliteDigitalAssetStore(db.Factory).List());

        var renewed = server with { ExpirationDate = date.AddYears(1), ExpirationTime = null, Link = null };
        Assert.True(store.Update(renewed));
        Assert.Equal(new[] { domain, renewed, membership }, new SqliteDigitalAssetStore(db.Factory).List());

        Assert.True(store.Delete(server.Id));
        Assert.False(store.Update(renewed));
        Assert.Equal(new[] { domain, membership }, new SqliteDigitalAssetStore(db.Factory).List());
    }
}
