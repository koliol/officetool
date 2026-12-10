using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Dzjlb.Api.Data;
using Dzjlb.Api.Services;
using Dzjlb.Core.Models;

namespace Dzjlb.Api.Controllers;

/// <summary>
/// 仪器台账：型号 + 编号，全公司共用一张表，供所有模板引用。
///
/// 目前只做"维护 + 查询"：模板里的仪器字段将按 <c>optionsFrom</c> 从
/// <c>GET /api/instruments/options</c> 取选项，避免每个模板各写一份清单。
/// </summary>
[ApiController]
[Route("api/instruments")]
public sealed class InstrumentsController(AppDbContext db) : ControllerBase
{
    private readonly AppDbContext _db = db;

    [HttpGet]
    public async Task<IReadOnlyList<InstrumentDto>> List(
        [FromQuery] string? keyword,
        [FromQuery] bool includeDisabled = false,
        CancellationToken ct = default)
    {
        var query = _db.Instruments.AsNoTracking();

        if (!includeDisabled)
        {
            query = query.Where(i => i.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim();
            query = query.Where(i => i.Model.Contains(kw) || i.SerialNo.Contains(kw));
        }

        return await query
            .OrderBy(i => i.Model)
            .ThenBy(i => i.SerialNo)
            .Select(i => new InstrumentDto(i.Id, i.Model, i.SerialNo, i.IsActive, i.Remark))
            .ToListAsync(ct);
    }

    /// <summary>供模板下拉取选项：只给在用仪器的"型号 / 编号"两列，不带管理信息。</summary>
    [HttpGet("options")]
    public async Task<InstrumentOptionsDto> Options(CancellationToken ct = default)
    {
        var rows = await _db.Instruments
            .AsNoTracking()
            .Where(i => i.IsActive)
            .OrderBy(i => i.Model)
            .ThenBy(i => i.SerialNo)
            .Select(i => new { i.Model, i.SerialNo })
            .ToListAsync(ct);

        return new InstrumentOptionsDto(
            rows.Select(r => r.Model).Distinct().ToList(),
            rows.Select(r => r.SerialNo).Distinct().ToList());
    }

    [HttpPost]
    public async Task<ActionResult<InstrumentDto>> Create(
        [FromBody] SaveInstrumentRequest request,
        CancellationToken ct = default)
    {
        var model = Require(request.Model, "型号");
        var serial = Require(request.SerialNo, "编号");

        if (await _db.Instruments.AnyAsync(i => i.Model == model && i.SerialNo == serial, ct))
        {
            throw new ConflictException($"同型号下编号重复：{model} / {serial}");
        }

        var now = DateTime.Now;
        var instrument = new Instrument
        {
            Model = model,
            SerialNo = serial,
            IsActive = request.IsActive ?? true,
            Remark = request.Remark?.Trim() ?? string.Empty,
            CreatedAt = now,
            UpdatedAt = now,
        };

        _db.Instruments.Add(instrument);
        await _db.SaveChangesAsync(ct);

        return new InstrumentDto(instrument.Id, instrument.Model, instrument.SerialNo, instrument.IsActive, instrument.Remark);
    }

    [HttpPut("{id:int}")]
    public async Task<InstrumentDto> Update(
        int id,
        [FromBody] SaveInstrumentRequest request,
        CancellationToken ct = default)
    {
        var instrument = await _db.Instruments.FirstOrDefaultAsync(i => i.Id == id, ct)
            ?? throw new NotFoundException("仪器不存在。");

        var model = Require(request.Model, "型号");
        var serial = Require(request.SerialNo, "编号");

        if (await _db.Instruments.AnyAsync(i => i.Id != id && i.Model == model && i.SerialNo == serial, ct))
        {
            throw new ConflictException($"同型号下编号重复：{model} / {serial}");
        }

        instrument.Model = model;
        instrument.SerialNo = serial;
        instrument.IsActive = request.IsActive ?? instrument.IsActive;
        instrument.Remark = request.Remark?.Trim() ?? instrument.Remark;
        instrument.UpdatedAt = DateTime.Now;

        await _db.SaveChangesAsync(ct);

        return new InstrumentDto(instrument.Id, instrument.Model, instrument.SerialNo, instrument.IsActive, instrument.Remark);
    }

    private static string Require(string? value, string name)
    {
        var text = value?.Trim() ?? string.Empty;

        if (text.Length == 0)
        {
            throw new BadRequestException($"{name}不能为空。");
        }

        return text;
    }
}

public sealed record InstrumentDto(int Id, string Model, string SerialNo, bool IsActive, string Remark);

public sealed record InstrumentOptionsDto(IReadOnlyList<string> Models, IReadOnlyList<string> SerialNos);

public sealed record SaveInstrumentRequest(string? Model, string? SerialNo, bool? IsActive, string? Remark);
