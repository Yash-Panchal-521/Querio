namespace Querio.Application.Common.Abstractions;

/// <summary>
/// Establishes which organization the current unit of work belongs to.
///
/// Separate from <see cref="ITenantContext"/> on purpose. Reading the tenant is something
/// everything does; setting it is something exactly three callers may do — the authorization
/// handler, once membership has been proven against the database; the ingestion worker, once it
/// has claimed a job that names its tenant; and the public demo, which can only ever adopt the
/// one organization named in configuration. Keeping the setter off the read interface is what
/// stops a fourth caller appearing without anyone noticing.
/// </summary>
public interface ITenantScope
{
    void Establish(Guid tenantId);
}
