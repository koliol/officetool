using Microsoft.EntityFrameworkCore;
using Dzjlb.Api.Controllers;
using Dzjlb.Api.Data;
using Dzjlb.Api.Services;
using Xunit;

namespace Dzjlb.Api.Tests;

/// <summary>
/// 仪器台账接口。这两条是它的核心约束：同型号内编号唯一、停用后不再出现在选项里。
/// 不测的话，问题会以"界面选不到仪器"的形式出现，排查成本高得多。
/// </summary>
public class InstrumentsTests : IDisposable
{
    private readonly AppDbContext _db;

    public InstrumentsTests()
    {
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={Path.Combine(Path.GetTempPath(), $"dzjlb-inst-{Guid.NewGuid():N}.db")}")
            .Options);

        _db.Database.EnsureCreated();
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task 同型号重复编号应被拒绝_不同型号同名编号可以()
    {
        var api = new InstrumentsController(_db);

        await api.Create(new SaveInstrumentRequest("APSS-2000", "SN-01", null, null, null, null));
        await api.Create(new SaveInstrumentRequest("e2695", "SN-01", null, null, null, null));

        await Assert.ThrowsAsync<ConflictException>(() =>
            api.Create(new SaveInstrumentRequest("APSS-2000", "SN-01", null, null, null, null)));
    }

    [Fact]
    public async Task 停用后的仪器不应出现在模板选项里()
    {
        var api = new InstrumentsController(_db);

        await api.Create(new SaveInstrumentRequest("APSS-2000", "SN-01", null, null, null, null));
        await api.Create(new SaveInstrumentRequest("APSS-2000", "SN-02", null, null, null, null));

        var id = (await _db.Instruments.SingleAsync(i => i.SerialNo == "SN-02")).Id;
        await api.Update(id, new SaveInstrumentRequest("APSS-2000", "SN-02", false, null, null, null));

        var options = await api.Options();

        Assert.Contains("SN-01", options.SerialNos);
        Assert.DoesNotContain("SN-02", options.SerialNos);
        Assert.Contains("APSS-2000", options.Models);
    }
}
