using System.Globalization;
using InferenceManager.Core;

namespace InferenceManager.UI.Views;

/// <summary>
/// Presentation-layer helpers for the configuration comparison dialog:
/// typed value formatting (booleans as On/Off, thousands-separated numbers,
/// readable monitoring states) and "show differences only" filtering.
/// Keeping both here means the comparison engine in Core stays free of any
/// display concerns and the behaviour is covered by automated tests.
/// </summary>
public static class ConfigurationComparisonDisplay
{
    /// <summary>Label shown for values that are unset or null.</summary>
    public const string UnsetValueLabel = "Not set";

    /// <summary>
    /// Label shown for unset values whose absence is meaningful engine-managed
    /// automatic behaviour (nullable inference controls such as GPU offload
    /// layers and CPU thread pool size).
    /// </summary>
    public const string AutomaticValueLabel = "Auto";

    /// <summary>Label shown for empty collections.</summary>
    public const string EmptyCollectionLabel = "(none)";

    /// <summary>Label of the live working-configuration comparison source.</summary>
    public const string CurrentSettingsLabel = "Current settings (live)";

    /// <summary>
    /// Prefix marking a saved profile in a selector or column heading, so a
    /// saved profile can never be visually confused with the live working
    /// configuration — even when the profile is deliberately named
    /// "Current settings (live)".
    /// </summary>
    public const string ProfileLabelPrefix = "Profile: ";

    /// <summary>
    /// Separator between the GPU identity and the metric in a friendly per-GPU
    /// row label. Mirrors the per-GPU row label separator used by
    /// <see cref="ConfigurationComparer.BuildGpuRowSetting"/> in Core, so a
    /// friendly label reads like "RTX 3070 — GPU temperature" and every metric
    /// stays individually identifiable.
    /// </summary>
    private const string GpuLabelSeparator = " — ";

    /// <summary>
    /// One selectable comparison source: the live working configuration or a
    /// single saved profile. Identity (not the label) distinguishes the live
    /// source from a saved profile, even when a profile is deliberately named
    /// to look like the live source.
    /// </summary>
    public sealed class ConfigurationComparisonSource
    {
        /// <summary>Display label shown in the selector.</summary>
        public required string Label { get; init; }

        /// <summary>The compared configuration, or null when unavailable.</summary>
        public InferenceServerSettings? Settings { get; init; }

        /// <summary>The saved profile backing this source; null for the live source.</summary>
        public ConfigurationProfile? Profile { get; init; }

        /// <summary>True for the live working-configuration source.</summary>
        public bool IsCurrentSettings => Profile is null;

        public override string ToString() => Label;
    }

    /// <summary>
    /// Builds the selector sources: the live working configuration first,
    /// followed by every saved profile in list order. The live source is a
    /// distinct identity even when a saved profile shares its label.
    /// </summary>
    public static IReadOnlyList<ConfigurationComparisonSource> BuildSources(
        IReadOnlyList<ConfigurationProfile> profiles,
        InferenceServerSettings? liveSettings)
    {
        var sources = new List<ConfigurationComparisonSource>
        {
            new() { Label = CurrentSettingsLabel, Settings = liveSettings, Profile = null },
        };

        foreach (var profile in profiles)
        {
            sources.Add(new ConfigurationComparisonSource
            {
                // Saved profiles are always labelled distinctly from the live
                // source; selection remains identity-based internally.
                Label = ProfileLabelPrefix + profile.Name,
                Settings = profile.Snapshot,
                Profile = profile,
            });
        }

        return sources;
    }

    /// <summary>
    /// Initial left selector index: the saved profile selected in Manage
    /// profiles, matched by profile identity (never by name), otherwise the
    /// protected verified baseline, otherwise the live configuration.
    /// </summary>
    public static int SelectInitialLeftIndex(
        IReadOnlyList<ConfigurationComparisonSource> sources,
        ConfigurationProfile? selectedProfile)
    {
        if (selectedProfile is not null)
        {
            for (var i = 0; i < sources.Count; i++)
            {
                if (ReferenceEquals(sources[i].Profile, selectedProfile))
                {
                    return i;
                }
            }
        }

        var baseline = IndexOf(sources, source => source.Profile is { IsProtectedBaseline: true });
        return baseline >= 0 ? baseline : 0;
    }

    /// <summary>Initial right selector index: always the live configuration.</summary>
    public static int SelectInitialRightIndex(IReadOnlyList<ConfigurationComparisonSource> sources)
    {
        return IndexOf(sources, source => source.IsCurrentSettings);
    }

    /// <summary>Returns the index of the first matching source, or -1.</summary>
    private static int IndexOf(IReadOnlyList<ConfigurationComparisonSource> sources, Func<ConfigurationComparisonSource, bool> predicate)
    {
        for (var i = 0; i < sources.Count; i++)
        {
            if (predicate(sources[i]))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// How a typed comparison value should be rendered. The choice is a pure
    /// presentation decision driven by the setting label; the underlying typed
    /// comparison semantics in Core are unaffected.
    /// </summary>
    public enum ComparisonValueFormat
    {
        /// <summary>Default rendering: booleans as On/Off, integers with readable thousands separators, collections comma-separated.</summary>
        Auto,

        /// <summary>Integers render without thousands separators (API ports such as 1234).</summary>
        PortNoGrouping,

        /// <summary>Collection items render one per line, preserving their original order (directory lists).</summary>
        OnePerLine,

        /// <summary>Unset values render as "Auto", marking engine-managed automatic behaviour.</summary>
        UnsetAsAutomatic,
    }

    /// <summary>
    /// Selects the value rendering for a comparison row based on its setting
    /// label: API ports never show thousands separators, directory lists show
    /// one entry per line, nullable inference controls mark unset values as
    /// "Auto", everything else uses the default rendering.
    /// </summary>
    public static ComparisonValueFormat FormatForSetting(string setting) => setting switch
    {
        ConfigurationComparer.ApiPortSettingLabel => ComparisonValueFormat.PortNoGrouping,
        ConfigurationComparer.BackendLibraryDirectoriesSettingLabel => ComparisonValueFormat.OnePerLine,
        ConfigurationComparer.ModelSearchDirectoriesSettingLabel => ComparisonValueFormat.OnePerLine,
        ConfigurationComparer.GpuOffloadLayersSettingLabel => ComparisonValueFormat.UnsetAsAutomatic,
        ConfigurationComparer.CpuThreadsSettingLabel => ComparisonValueFormat.UnsetAsAutomatic,
        _ => ComparisonValueFormat.Auto,
    };

    /// <summary>
    /// Formats a typed comparison value for display. Boolean values render as
    /// On/Off; numeric values use readable thousands separators unless the
    /// format suppresses them (API ports); unset values are clearly labelled;
    /// collection order is preserved; monitoring states distinguish explicit
    /// overrides from inherited preferences and flag unreliable sensors —
    /// never relying on colour alone.
    /// </summary>
    public static string FormatValue(object? value, ComparisonValueFormat format = ComparisonValueFormat.Auto) => value switch
    {
        null => format == ComparisonValueFormat.UnsetAsAutomatic ? AutomaticValueLabel : UnsetValueLabel,
        bool flag => flag ? "On" : "Off",
        int number => format == ComparisonValueFormat.PortNoGrouping
            ? number.ToString("0", CultureInfo.InvariantCulture)
            : number.ToString("N0", CultureInfo.InvariantCulture),
        string text => text.Length == 0 ? UnsetValueLabel : text,
        MonitoringMode mode => mode.ToString(),
        MonitoringMetricComparison comparison => FormatMetricComparison(comparison),
        System.Collections.IEnumerable sequence => FormatSequence(sequence, format),
        _ => value.ToString() ?? UnsetValueLabel,
    };

    /// <summary>
    /// Applies the "Show differences only" preference: when enabled, only
    /// differing rows remain and groups that become empty are removed. The
    /// original result is never mutated.
    /// </summary>
    public static IReadOnlyList<ConfigurationComparisonGroup> Filter(
        IReadOnlyList<ConfigurationComparisonGroup> groups,
        bool differencesOnly)
    {
        if (!differencesOnly)
        {
            return groups;
        }

        var filtered = new List<ConfigurationComparisonGroup>();
        foreach (var group in groups)
        {
            var rows = group.Rows.Where(row => row.IsDifferent).ToList();
            if (rows.Count > 0)
            {
                filtered.Add(new ConfigurationComparisonGroup
                {
                    Title = group.Title,
                    Rows = rows,
                });
            }
        }

        return filtered;
    }

    private static string FormatSequence(System.Collections.IEnumerable sequence, ComparisonValueFormat format)
    {
        var items = sequence.Cast<object?>().ToList();
        if (items.Count == 0)
        {
            return EmptyCollectionLabel;
        }

        var separator = format == ComparisonValueFormat.OnePerLine ? Environment.NewLine : ", ";
        return string.Join(separator, items.Select(item => FormatValue(item)));
    }

    /// <summary>
    /// Replaces the raw stable GPU identity key embedded in a per-GPU
    /// monitoring row label with a friendly GPU name when the cached hardware
    /// inventory can identify the key unambiguously. Identical GPU models are
    /// disambiguated with their device identifier. When no friendly name is
    /// available the original label — containing the full stable identity —
    /// is returned unchanged: a device identity is never invented and a
    /// preference is never associated with the wrong GPU. Non-GPU labels are
    /// returned unchanged. Reading the inventory only consumes what has already
    /// been discovered; it never triggers a new discovery or poll.
    /// </summary>
    public static string ResolveGpuSettingLabel(string setting, HostInventory? inventory)
    {
        if (inventory is null || inventory.Gpus.Count == 0)
        {
            return setting;
        }

        if (!ConfigurationComparer.TryParseGpuRowSetting(setting, out var gpuKey, out var metricLabel))
        {
            return setting;
        }

        var friendly = FriendlyGpuLabel(gpuKey, inventory);

        // The friendly GPU name replaces only the stable identity portion of
        // the label; the metric label is always retained so different GPU
        // metrics on the same card stay individually identifiable
        // ("RTX 3070 — GPU temperature", not just "RTX 3070").
        return friendly is null ? setting : friendly + GpuLabelSeparator + metricLabel;
    }

    /// <summary>
    /// Friendly display name for a stable GPU key: the marketing name, with
    /// the PCI bus address (or GPU UUID) appended when several cards share
    /// the same name. Returns null when the key cannot be matched to exactly
    /// one discovered GPU or when that GPU has no name — callers must then
    /// keep the raw stable identifier.
    /// </summary>
    private static string? FriendlyGpuLabel(string stableKey, HostInventory inventory)
    {
        // A friendly name is only resolved when exactly one inventory entry
        // matches the stable identity. Zero or multiple matches mean the
        // identity is ambiguous — the raw comparison label is retained and
        // the intended physical GPU is never guessed.
        var matches = inventory.Gpus.Where(gpu =>
            string.Equals(MonitoringSettings.StableKey(gpu.Uuid, gpu.DeviceId, gpu.Index), stableKey, StringComparison.Ordinal)).ToList();

        if (matches.Count != 1 || matches[0].Name is not { } rawName)
        {
            return null;
        }

        var match = matches[0];

        var name = rawName.Trim();
        if (name.Length == 0)
        {
            return null;
        }

        // Disambiguate identical models so physically separate cards never look
        // like the same preference target. The discriminator must uniquely
        // identify this device within the identical-model group; preference
        // order: unique trimmed PCI bus address, then unique trimmed GPU UUID,
        // then the existing stable index-only key when that is the only
        // available identity. When none resolves unambiguously the raw
        // comparison label is retained — identity is never guessed.
        var identical = inventory.Gpus
            .Where(gpu => string.Equals(gpu.Name?.Trim(), name, StringComparison.Ordinal))
            .ToList();
        if (identical.Count > 1)
        {
            var device = match.DeviceId?.Trim();
            var uuid = match.Uuid?.Trim();
            string? discriminator;

            if (!string.IsNullOrWhiteSpace(device) && identical.Count(gpu => gpu.DeviceId?.Trim() == device) == 1)
            {
                discriminator = device;
            }
            else if (!string.IsNullOrWhiteSpace(uuid) && identical.Count(gpu => gpu.Uuid?.Trim() == uuid) == 1)
            {
                discriminator = uuid;
            }
            else if (identical.All(gpu => string.IsNullOrWhiteSpace(gpu.DeviceId) && string.IsNullOrWhiteSpace(gpu.Uuid)))
            {
                // Index-based stable keys are the only available identity.
                discriminator = stableKey;
            }
            else
            {
                return null;
            }

            name += $" ({discriminator})";
        }

        return name;
    }

    private static string FormatMetricComparison(MonitoringMetricComparison comparison)
    {
        // Legacy Hidden states are already normalised to Disabled by the
        // comparison engine, so only two visible states exist. Global rows are
        // never labelled as inherited — only per-GPU rows inherit from the
        // global preference.
        var text = comparison.State == MonitoringMetricState.Displayed ? "On" : "Off";
        if (!comparison.StateIsExplicit && !comparison.IsGlobal)
        {
            text += " (inherited)";
        }

        if (comparison.Unreliable)
        {
            text += " · unreliable";
        }

        return text;
    }
}