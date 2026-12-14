using System.Globalization;

namespace InferenceManager.Core;

/// <summary>
/// Pure, testable parsers for the raw system text that platform readers collect
/// (nvidia-smi CSV output, /proc/stat, /proc/meminfo, /proc/modules,
/// /proc/cpuinfo and /etc/os-release). Keeping parsing separate from I/O lets
/// every branch — including missing metrics and unsupported values — be verified
/// with fixtures instead of physical hardware.
/// </summary>
public static class HardwareParsers
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    // ---- nvidia-smi ----------------------------------------------------

    /// <summary>
    /// Query strings handed to nvidia-smi (used with --format=csv,noheader,nounits).
    /// Column order here must match the positional parsers below.
    /// </summary>
    public static class NvidiaSmiQueries
    {
        public const string Inventory = "index,uuid,name,pci.bus_id,memory.total";
        public const string DriverVersion = "driver_version";
        public const string Metrics = "index,utilization.gpu,memory.used,memory.total,temperature.gpu,power.draw,fan.speed";
    }

    /// <summary>Splits raw nvidia-smi CSV output into trimmed fields, handling double-quoted values.</summary>
    public static IReadOnlyList<string[]> ParseCsvRows(string? csv)
    {
        var rows = new List<string[]>();
        if (string.IsNullOrWhiteSpace(csv))
        {
            return rows;
        }

        foreach (var rawLine in csv.Split('\n'))
        {
            var line = rawLine.Trim().TrimEnd('\r');
            if (line.Length == 0)
            {
                continue;
            }

            rows.Add(SplitCsvLine(line));
        }

        return rows;
    }

    private static string[] SplitCsvLine(string line)
    {
        var fields = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == ',' && !inQuotes)
            {
                fields.Add(current.ToString().Trim());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        fields.Add(current.ToString().Trim());
        return fields.ToArray();
    }

    /// <summary>
    /// Parses nvidia-smi inventory output produced with
    /// --query-gpu=index,uuid,name,pci.bus_id,memory.total
    /// (csv,noheader,nounits). Five-field rows carry the GPU UUID; four-field
    /// rows (the layout used before UUIDs were requested) are still accepted so
    /// persisted fixtures and older drivers keep working. Memory is reported in
    /// MiB and converted to bytes. Missing or unsupported values become null
    /// rather than fabricated numbers.
    /// </summary>
    public static IReadOnlyList<GpuInventoryInfo> ParseGpuInventory(string? csv)
    {
        var gpus = new List<GpuInventoryInfo>();

        foreach (var fields in ParseCsvRows(csv))
        {
            // Current layout: index,uuid,name,pci.bus_id,memory.total
            // Legacy layout:  index,name,pci.bus_id,memory.total
            var hasUuidColumn = fields.Length >= 5;
            var nameColumn = hasUuidColumn ? 2 : 1;
            var busColumn = hasUuidColumn ? 3 : 2;
            var memoryColumn = hasUuidColumn ? 4 : 3;

            var index = ParseOptionalInt(Field(fields, 0)) ?? gpus.Count;
            var uuid = hasUuidColumn ? NullIfUnusable(Field(fields, 1)) : null;
            var name = NullIfUnusable(Field(fields, nameColumn));
            var deviceId = NullIfUnusable(Field(fields, busColumn));
            var memoryMiB = ParseOptionalDouble(Field(fields, memoryColumn));
            var memoryBytes = memoryMiB.HasValue ? (long?)(memoryMiB.Value * 1024 * 1024) : null;

            gpus.Add(new GpuInventoryInfo
            {
                Index = index,
                Name = name,
                Uuid = uuid,
                DeviceId = deviceId,
                DedicatedMemoryBytes = memoryBytes,
            });
        }

        return gpus;
    }

    /// <summary>
    /// Parses live GPU metrics produced with
    /// --query-gpu=index,utilization.gpu,memory.used,memory.total,temperature.gpu,power.draw,fan.speed
    /// (csv,noheader,nounits). Values reported as [N/A], [Not Supported] or
    /// empty become null.
    /// </summary>
    public static IReadOnlyList<GpuLiveSample> ParseGpuSamples(string? csv)
    {
        var samples = new List<GpuLiveSample>();

        foreach (var fields in ParseCsvRows(csv))
        {
            var index = ParseOptionalInt(Field(fields, 0)) ?? samples.Count;

            samples.Add(new GpuLiveSample
            {
                Index = index,
                UtilizationPercent = ParseOptionalDouble(Field(fields, 1)),
                MemoryUsedBytes = BytesFromMiB(ParseOptionalDouble(Field(fields, 2))),
                MemoryTotalBytes = BytesFromMiB(ParseOptionalDouble(Field(fields, 3))),
                TemperatureCelsius = ParseOptionalDouble(Field(fields, 4)),
                PowerDrawWatts = ParseOptionalDouble(Field(fields, 5)),
                FanSpeedPercent = ParseOptionalDouble(Field(fields, 6)),
            });
        }

        return samples;
    }

    /// <summary>Extracts the driver version string from nvidia-smi query output, or null.</summary>
    public static string? ParseDriverVersion(string? csv)
    {
        foreach (var fields in ParseCsvRows(csv))
        {
            var version = NullIfUnusable(Field(fields, 0));
            if (version is not null)
            {
                return version;
            }
        }

        return null;
    }

    // ---- /proc ------------------------------------------------------------

    /// <summary>
    /// Parses the aggregate "cpu" line of /proc/stat into cumulative tick counts.
    /// Idle includes the iowait column, matching common usage. Returns null when
    /// the line is absent or malformed.
    /// </summary>
    public static CpuTimeSnapshot? ParseProcStatCpuTimes(string? procStatContent)
    {
        if (string.IsNullOrEmpty(procStatContent))
        {
            return null;
        }

        foreach (var rawLine in procStatContent.Split('\n'))
        {
            var line = rawLine.Trim();
            if (!line.StartsWith("cpu ", StringComparison.Ordinal))
            {
                continue;
            }

            var parts = line.Substring(4).Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            long idle = 0;
            long total = 0;

            // Columns after the label: user nice system idle iowait irq softirq steal ...
            for (var i = 0; i < parts.Length; i++)
            {
                if (!long.TryParse(parts[i], NumberStyles.Integer, Invariant, out var value))
                {
                    continue;
                }

                total += value;
                if (i is 3 or 4) // idle and iowait
                {
                    idle += value;
                }
            }

            if (total <= 0)
            {
                return null;
            }

            return new CpuTimeSnapshot(IdleTicks: idle, TotalTicks: total);
        }

        return null;
    }

    /// <summary>
    /// Parses /proc/meminfo into total and used bytes. Used memory is
    /// total - available, with MemFree as a fallback when MemAvailable is
    /// absent (older kernels). Returns null when neither value is present.
    /// </summary>
    public static MemoryUsage? ParseProcMemInfo(string? memInfoContent)
    {
        if (string.IsNullOrEmpty(memInfoContent))
        {
            return null;
        }

        long? totalKb = null;
        long? availableKb = null;
        long? freeKb = null;

        foreach (var rawLine in memInfoContent.Split('\n'))
        {
            var line = rawLine.Trim();
            var separator = line.IndexOf(':');
            if (separator <= 0)
            {
                continue;
            }

            var key = line.Substring(0, separator).Trim();
            var valueText = line.Substring(separator + 1).Trim();
            var valueEnd = valueText.IndexOf(' ');
            if (valueEnd >= 0)
            {
                valueText = valueText.Substring(0, valueEnd);
            }

            if (!long.TryParse(valueText, NumberStyles.Integer, Invariant, out var valueKb))
            {
                continue;
            }

            switch (key)
            {
                case "MemTotal":
                    totalKb = valueKb;
                    break;
                case "MemAvailable":
                    availableKb = valueKb;
                    break;
                case "MemFree":
                    freeKb = valueKb;
                    break;
            }
        }

        if (!totalKb.HasValue)
        {
            return null;
        }

        var available = availableKb ?? freeKb;
        var usedKb = available.HasValue ? Math.Clamp(totalKb.Value - available.Value, 0, totalKb.Value) : totalKb.Value;

        return new MemoryUsage(
            TotalBytes: totalKb.Value * 1024,
            UsedBytes: usedKb * 1024);
    }

    /// <summary>Extracts the first "model name" value from /proc/cpuinfo content.</summary>
    public static string? ParseCpuModelName(string? cpuInfoContent)
    {
        if (string.IsNullOrEmpty(cpuInfoContent))
        {
            return null;
        }

        foreach (var rawLine in cpuInfoContent.Split('\n'))
        {
            var line = rawLine.Trim();
            const string prefix = "model name";
            if (!line.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var separator = line.IndexOf(':');
            if (separator < 0)
            {
                continue;
            }

            var value = line.Substring(separator + 1).Trim();
            if (value.Length > 0)
            {
                return value;
            }
        }

        return null;
    }

    /// <summary>
    /// Counts distinct "processor" entries in /proc/cpuinfo content, which
    /// equals the number of logical processors the kernel exposes. Returns null
    /// when the content is empty or contains no processor entries.
    /// </summary>
    public static int? CountLogicalProcessors(string? cpuInfoContent)
    {
        if (string.IsNullOrEmpty(cpuInfoContent))
        {
            return null;
        }

        var count = 0;
        foreach (var rawLine in cpuInfoContent.Split('\n'))
        {
            var line = rawLine.Trim();
            if (!line.StartsWith("processor", StringComparison.Ordinal))
            {
                continue;
            }

            var separator = line.IndexOf(':');
            if (separator < 0)
            {
                continue;
            }

            if (long.TryParse(line.Substring(separator + 1).Trim(), NumberStyles.Integer, Invariant, out _))
            {
                count++;
            }
        }

        return count > 0 ? count : null;
    }

    /// <summary>
    /// Determines the active NVIDIA kernel driver from /proc/modules or lsmod
    /// lines ("name size ..."). The NVDRIVER module is named nvidia_rs; the
    /// official driver module is named nvidia. The user-space version reported
    /// by nvidia-smi is never used for this decision.
    /// </summary>
    public static NvDriverInfo DetectDriverFromModules(IEnumerable<string>? moduleLines)
    {
        var names = new List<string>();

        if (moduleLines is not null)
        {
            foreach (var rawLine in moduleLines)
            {
                var line = rawLine.Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                var name = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (name.Length > 0)
                {
                    names.Add(name[0].ToLowerInvariant());
                }
            }
        }

        if (names.Contains("nvidia_rs"))
        {
            return new NvDriverInfo { Kind = NvDriverKind.NvDriver, ModuleName = "nvidia_rs" };
        }

        if (names.Contains("nvidia"))
        {
            return new NvDriverInfo { Kind = NvDriverKind.OfficialNvidia, ModuleName = "nvidia" };
        }

        return new NvDriverInfo { Kind = NvDriverKind.Unknown };
    }

    /// <summary>Extracts PRETTY_NAME from /etc/os-release content (used when OSDescription is empty).</summary>
    public static string? ParseOsReleasePrettyName(string? osReleaseContent)
    {
        if (string.IsNullOrEmpty(osReleaseContent))
        {
            return null;
        }

        foreach (var rawLine in osReleaseContent.Split('\n'))
        {
            var line = rawLine.Trim();
            const string prefix = "PRETTY_NAME=";
            if (!line.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var value = line.Substring(prefix.Length).Trim().Trim('"');
            if (value.Length > 0)
            {
                return value;
            }
        }

        return null;
    }

    // ---- helpers ---------------------------------------------------------------

    private static string? Field(string[] fields, int index) =>
        index >= 0 && index < fields.Length ? fields[index] : null;

    private static string? NullIfUnusable(string? value) =>
        string.IsNullOrWhiteSpace(value) || value.StartsWith("[", StringComparison.Ordinal) ? null : value;

    private static long? BytesFromMiB(double? mebibytes) =>
        mebibytes.HasValue ? (long)(mebibytes.Value * 1024 * 1024) : null;

    private static int? ParseOptionalInt(string? value) =>
        int.TryParse(value, NumberStyles.Integer, Invariant, out var parsed) ? parsed : null;

    private static double? ParseOptionalDouble(string? value) =>
        double.TryParse(value, NumberStyles.Float, Invariant, out var parsed) ? parsed : null;
}

/// <summary>Cumulative CPU tick counts used to derive utilisation between two samples.</summary>
public readonly record struct CpuTimeSnapshot(long IdleTicks, long TotalTicks);

/// <summary>System memory totals in bytes.</summary>
public readonly record struct MemoryUsage(long TotalBytes, long UsedBytes);