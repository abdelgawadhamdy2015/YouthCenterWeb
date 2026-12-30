using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YouthCenterWeb.Models;
using YouthCenterWeb.YouthCenterWeb.Application.Common.Constants;
using YouthCenterWeb.YouthCenterWeb.Application.Common.Enums;
using YouthCenterWeb.YouthCenterWeb.Application.Common.Extentions;
using YouthCenterWeb.YouthCenterWeb.Domain.Entities;
using YouthCenterWeb.YouthCenterWeb.Infrastructure.Data;

namespace YouthCenterWeb.YouthCenterWeb.Api.Controllers;

[ApiController]
[Route("api/payment-settings")]
[Authorize]
public sealed class PaymentSettingsController(AppDbContext db, IConfiguration configuration) : ControllerBase
{
    [HttpGet("center/{youthCenterId:int}")]
    public async Task<IActionResult> Get(int youthCenterId, CancellationToken cancellationToken)
    {
        if (youthCenterId <= 0)
            return BadRequest(new BaseResponse<PaymentSettingsResponse> { Result = 0 });

        var onlinePaymentsEnabled = configuration.GetValue<bool>("Payments:Enabled");
        var center = await db.YouthCenters
            .AsNoTracking()
            .Where(x => x.Id == youthCenterId)
            .Select(x => new PaymentSettingsResponse(x.Id, x.PaymentMode, onlinePaymentsEnabled))
            .FirstOrDefaultAsync(cancellationToken);

        if (center is null)
            return NotFound(new BaseResponse<PaymentSettingsResponse> { Result = 0 });

        return Ok(new BaseResponse<PaymentSettingsResponse> { Result = 1, Data = center });
    }

    [HttpPut]
    [Authorize(Policy = Policies.RequireAdmin)]
    public async Task<IActionResult> Update(
        [FromBody] UpdatePaymentSettingsRequest request,
        CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(request.PaymentMode))
            return BadRequest(new BaseResponse<object> { Result = 0 });

        if (request.PaymentMode != PaymentMode.Cash &&
            !configuration.GetValue<bool>("Payments:Enabled"))
        {
            return BadRequest(new BaseResponse<object>
            {
                Result = 0,
                Alert = new Alert
                {
                    MessageAr = "الدفع الإلكتروني غير مفعل على الخادم حالياً.",
                    MessageEn = "Online payments are disabled in the server configuration."
                }
            });
        }

        var role = User.GetRole();
        var centerId = role == UserRole.Admin
            ? User.GetYouthCenterId()
            : request.YouthCenterId;

        if (centerId is null or <= 0)
            return BadRequest(new BaseResponse<object> { Result = 0 });

        var center = await db.YouthCenters
            .FirstOrDefaultAsync(x => x.Id == centerId.Value, cancellationToken);

        if (center is null)
            return NotFound(new BaseResponse<object> { Result = 0 });

        center.PaymentMode = request.PaymentMode;
        await db.SaveChangesAsync(cancellationToken);

        return Ok(new BaseResponse<PaymentSettingsResponse>
        {
            Result = 1,
            Data = new PaymentSettingsResponse(
                center.Id,
                center.PaymentMode,
                configuration.GetValue<bool>("Payments:Enabled"))
        });
    }
}

public sealed record UpdatePaymentSettingsRequest(int? YouthCenterId, PaymentMode PaymentMode);
public sealed record PaymentSettingsResponse(int YouthCenterId, PaymentMode PaymentMode, bool OnlinePaymentsEnabled);
