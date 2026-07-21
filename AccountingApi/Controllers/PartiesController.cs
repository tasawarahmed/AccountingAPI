using AccountingApi.Dtos;
using AccountingApi.Security;
using AccountingApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AccountingApi.Controllers;

[ApiController]
[Route("api/parties")]
[Authorize]
public class PartiesController : ControllerBase
{
    private readonly IPartyService _partyService;
    public PartiesController(IPartyService partyService) => _partyService = partyService;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<PartyResponse>>> List([FromQuery] string? type, CancellationToken ct)
        => Ok(await _partyService.ListAsync(type, ct));

    [HttpGet("{partyId:int}")]
    public async Task<ActionResult<PartyResponse>> Get(int partyId, CancellationToken ct)
        => Ok(await _partyService.GetAsync(partyId, ct));

    [HttpPost]
    [Authorize(Policy = "Permission:PARTY_MANAGE")]
    public async Task<ActionResult<PartyResponse>> Create(PartyCreateRequest request, CancellationToken ct)
    {
        var created = await _partyService.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { partyId = created.PartyId }, created);
    }

    [HttpPut("{partyId:int}")]
    [Authorize(Policy = "Permission:PARTY_MANAGE")]
    public async Task<ActionResult<PartyResponse>> Update(int partyId, PartyUpdateRequest request, CancellationToken ct)
        => Ok(await _partyService.UpdateAsync(partyId, request, ct));
}
