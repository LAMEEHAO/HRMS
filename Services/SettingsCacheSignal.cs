namespace HrmsLogin.Services;

/// <summary>
/// Version stamp folded into settings, theme, timezone, and appearance cache keys so edits
/// in Company, SystemParameterSetup, or Appearance take effect on the next request without
/// waiting for short memory-cache TTLs to expire.
/// </summary>
public interface ISettingsCacheSignal
{
    long Version { get; }
    void Invalidate();
}

public sealed class SettingsCacheSignal : ISettingsCacheSignal
{
    private long _version;

    public long Version => Interlocked.Read(ref _version);

    public void Invalidate() => Interlocked.Increment(ref _version);
}
