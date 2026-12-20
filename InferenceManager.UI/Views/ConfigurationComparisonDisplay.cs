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

    /// <summary>Label shown for empty collections.</summary>
    public const string EmptyCollectionLabel = "(none)";

    /// <summary>Label of the live working-configuration comparison source.</summary>
    public const string CurrentSettingsLabel = "Current settings (live)";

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
                Label = profile.Name,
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
    /// Formats a typed comparison value for display. Boolean values render as
    /// On/Off; numeric values use readable thousands separators; unset values
    /// are clearly labelled; collection order is preserved; monitoring states
    /// distinguish explicit overrides from inherited preferences and flag
    /// unreliable sensors — never relying on colour alone.
    /// </summary>
    public static string FormatValue(object? value) => value switch
    {
        null => UnsetValueLabel,
        bool flag => flag ? "On" : "Off",
        int number => number.ToString("N0", CultureInfo.InvariantCulture),
        string text => text.Length == 0 ? UnsetValueLabel : text,
        MonitoringMode mode => mode.ToString(),
        MonitoringMetricComparison comparison => FormatMetricComparison(comparison),
        System.Collections.IEnumerable sequence => FormatSequence(sequence),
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

    private static string FormatSequence(System.Collections.IEnumerable sequence)
    {
        var items = sequence.Cast<object?>().ToList();
        return items.Count == 0
            ? EmptyCollectionLabel
            : string.Join(", ", items.Select(FormatValue));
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