using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;

namespace HrmsLogin.Pages.Payroll;

[Authorize]
public sealed class EisSchedulesModel(
    HrmsDbContext context,
    IHrmsAuditWriter audit,
    INavigationPermissionService navigation,
    IWebHostEnvironment env
) : ContributionSchedulesPageBase(context, audit, navigation, env)
{
    public override string Scheme => ContributionSchemes.Eis;
    public override string PageName => "/Payroll/EisSchedules";
    public override string SetupTab => "eisTab";
}
