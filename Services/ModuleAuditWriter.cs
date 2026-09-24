namespace HrmsLogin.Services;

public interface IModuleAuditWriter
{
    /// <summary>
    /// Adds an audit_logs row for a Module change to the current DbContext change
    /// tracker. The caller is responsible for SaveChanges so the audit row and the
    /// business change commit in the same transaction.
    /// </summary>
    void Record(ModuleAuditAction action, long moduleId, string description, object metadata);
}

public enum ModuleAuditAction
{
    Create,
    Update,
    Delete
}

/// <summary>
/// Module-specific facade over the shared audit writer. Keeps the Module Setup
/// service unchanged while the underlying implementation is reused by other
/// setup functions.
/// </summary>
public sealed class ModuleAuditWriter(IHrmsAuditWriter inner) : IModuleAuditWriter
{
    public void Record(ModuleAuditAction action, long moduleId, string description, object metadata) =>
        inner.Record("Module", Map(action), moduleId, description, metadata);

    private static AuditAction Map(ModuleAuditAction action) => action switch
    {
        ModuleAuditAction.Create => AuditAction.Create,
        ModuleAuditAction.Delete => AuditAction.Delete,
        _ => AuditAction.Update
    };
}
