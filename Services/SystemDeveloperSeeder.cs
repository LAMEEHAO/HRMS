namespace HrmsLogin.Services;

public static class SystemDeveloperSeeder
{
    public static Task SeedAsync(IServiceProvider services) =>
        RoleDemoAccountSeeder.SeedSystemDeveloperAsync(services);
}
