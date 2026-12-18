namespace InferenceManager.Core;

/// <summary>
/// A named, independently persisted configuration snapshot. The snapshot
/// reuses <see cref="InferenceServerSettings"/> so every currently supported
/// configuration field is captured without introducing parallel configuration
/// types. Credentials (API keys) are never part of a snapshot: profiles are
/// ordinary, exportable configuration and must not carry secrets.
/// </summary>
public sealed class ConfigurationProfile
{
    /// <summary>Stable identity for this profile; never changes across saves.</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>User-visible profile name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>UTC creation timestamp recorded when the profile was created.</summary>
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Marks the protected verified-baseline profile required by
    /// SPECIFICATION.md. Baseline profiles must not be silently
    /// overwritten or deleted; deletion/management is deferred to a later
    /// focused increment.
    /// </summary>
    public bool IsProtectedBaseline { get; set; }

    /// <summary>
    /// Independent deep copy of the configuration captured at creation time.
    /// Never shares mutable collections or references with live settings and
    /// never contains an API key.
    /// </summary>
    public InferenceServerSettings? Snapshot { get; set; }
}