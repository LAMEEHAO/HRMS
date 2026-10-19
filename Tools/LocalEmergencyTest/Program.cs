using System.Diagnostics;
using HrmsLogin.Data;
using HrmsLogin.Services;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

// Uses the existing HRMS database only after its separately approved manual migration.
// Never creates a database, applies migrations, seeds accounts or provisions eligibility.
var root=new DirectoryInfo(AppContext.BaseDirectory);
while(root!=null&&!File.Exists(Path.Combine(root.FullName,"HRMS.Login.csproj")))root=root.Parent;
if(root==null)throw new InvalidOperationException("Run from your HQHRMS checkout.");
var config=new ConfigurationBuilder().SetBasePath(root.FullName)
    .AddJsonFile("appsettings.json").AddJsonFile("appsettings.Development.json",true)
    .AddUserSecrets("hqhrms-local-development").AddEnvironmentVariables().Build();
var connectionString=config.GetConnectionString("HRMS")??throw new InvalidOperationException("Configure the existing HRMS SQL connection first.");
var connection=new SqlConnectionStringBuilder(connectionString);
if(!connection.InitialCatalog.Equals("HRMS",StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("This local launcher requires the explicitly selected existing HRMS database.");
await using(var db=new HrmsDbContext(new DbContextOptionsBuilder<HrmsDbContext>().UseSqlServer(connectionString).Options))
{
    var ready=await EmergencyAccessService.SchemaReadyAsync(db,default);
    Console.WriteLine($"Using existing database: {connection.InitialCatalog}. Emergency schema ready: {ready}.");
    if(args.Contains("--inspect"))return 0;
    if(!ready)throw new InvalidOperationException("Emergency schema is missing. Approve and apply migration 116 separately first. This launcher made no database changes.");
}
var start=new ProcessStartInfo("dotnet") { WorkingDirectory=root.FullName,UseShellExecute=false };
foreach(var arg in new[]{"run","--project","HRMS.Login.csproj","--no-launch-profile","--no-restore","--urls","http://127.0.0.1:7258"})start.ArgumentList.Add(arg);
start.Environment["ASPNETCORE_ENVIRONMENT"]="Development";
start.Environment["DOTNET_HOSTBUILDER__RELOADCONFIGONCHANGE"]="false";
start.Environment["ConnectionStrings__HRMS"]=connectionString;
start.Environment["LocalEmergencyTest__Enabled"]="true";
start.Environment["EmergencyAccess__Enabled"]="true";
start.Environment["EmergencyAccess__ProductionEnabled"]="false";
start.Environment["EmergencyAccess__ProductionControlsApproved"]="false";
start.Environment["Notifications__Enabled"]="false";
start.Environment["Notifications__EmailDeliveryEnabled"]="false";
start.Environment["Recruitment__BackgroundProcessingEnabled"]="false";
start.Environment["Recruitment__Smtp__Host"]="";
start.Environment["Recruitment__PublicBaseUrl"]="http://127.0.0.1:7258";
Console.WriteLine("Uses real HRMS records and existing accounts. Actions and audits persist; this is not a disposable sandbox.");
Console.WriteLine("Open http://127.0.0.1:7258/Dashboard/EmergencyAccess. Emails/background messages are disabled in this local process.");
Console.WriteLine("Use two independently authorized, existing staff-linked accounts. No accounts or emergency grants are created by this launcher.");
using var process=Process.Start(start)??throw new InvalidOperationException("Could not start the local HRMS app.");
Console.CancelKeyPress+=(_,e)=>{e.Cancel=true;try{if(!process.HasExited)process.Kill(entireProcessTree:true);}catch(InvalidOperationException){}};
await process.WaitForExitAsync();return process.ExitCode;
