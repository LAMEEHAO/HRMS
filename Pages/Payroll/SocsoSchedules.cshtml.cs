using HrmsLogin.Data;
using HrmsLogin.Models;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Authorization;

namespace HrmsLogin.Pages.Payroll;

[Authorize]
public sealed class SocsoSchedulesModel(
    HrmsDbContext context,
    IHrmsAuditWriter audit,
    INavigationPermissionService navigation,
    IWebHostEnvironment env
) : ContributionSchedulesPageBase(context, audit, navigation, env)
{
    public override string Scheme => ContributionSchemes.Socso;
    public override string PageName => "/Payroll/SocsoSchedules";
    public override string SetupTab => "socsoTab";
}
