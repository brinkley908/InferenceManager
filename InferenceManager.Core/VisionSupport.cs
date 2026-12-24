using System.Text;

namespace InferenceManager.Core;

/// <summary>
/// Vision capability of the selected model as established from the strongest
/// available local evidence. Unknown is never treated as text-only.
/// </summary>
public enum ModelVisionCapability
{
    /// <summary>Metadata positively identifies a text-only architecture.</summary>
    TextOnlyConfirmed,

    /// <summary>Vision capability is positively established (metadata or projector evidence).</summary>
    VisionCapable,

    /// <summary>Capability cannot be determined reliably from available evidence.</summary>
    Unknown,
}

/// <summary>
/// Vision support of the configured inference backend. The installed LM
/// Studio bundled llama.cpp backend on the deployment host was verified via
/// --help to accept --mmproj FILE, --mmproj-auto, --no-mmproj,
/// --no-mmproj-auto, --mmproj-offload, --no-mmproj-offload and
/// --mmproj-device DEVICE. Other backend builds are not assumed to support
/// these arguments.
/// </summary>
public enum BackendVisionCapability
{
    /// <summary>No backend configured, or capability cannot be determined.</summary>
    Unknown,

    /// <summary>The configured backend is not a llama.cpp-family backend.</summary>
    Unsupported,

    /// <summary>
    /// The backend is llama.cpp-family. The installed deployment backend's
    /// argument availability is verified; live model-loading behaviour still
    /// requires acceptance testing.
    /// </summary>
    SupportedUnverified,
}

/// <summary>
/// Compatibility between the selected multimodal projector file and the
/// selected model, established from GGUF metadata where possible and from
/// file-name patterns otherwise.
/// </summary>
public enum ProjectorCompatibility
{
    /// <summary>Not applicable: the model is confirmed text-only.</summary>
    NotApplicable,

    /// <summary>No projector has been selected.</summary>
    NotSelected,

    /// <summary>The configured projector file does not exist.</summary>
    Missing,

    /// <summary>Compatibility is positively established (metadata or name evidence).</summary>
    Compatible,

    /// <summary>Metadata positively shows the projector belongs to a different architecture.</summary>
    Incompatible,

    /// <summary>Compatibility could not be established from available evidence.</summary>
    Unverified,
}

/// <summary>
/// The consolidated vision checkbox behaviour state, mirroring the required
/// behaviour table: NotApplicable, Supported, ProjectorRequired,
/// BackendUnsupported, BackendCapabilityUnverified and CapabilityNotVerified.
/// The vision toggle is editable only in the <see cref="Supported"/> state.
/// </summary>
public enum VisionCapabilityState
{
    NotApplicable,
    Supported,
    ProjectorRequired,
    BackendUnsupported,
    BackendCapabilityUnverified,
    CapabilityNotVerified,
}

/// <summary>Result of evaluating vision capability for a model/backend/projector combination.</summary>
public sealed record VisionAssessment
{
    public required ModelVisionCapability ModelCapability { get; init; }

    /// <summary>How the model capability was established, or null when unknown.</summary>
    public string? CapabilityEvidence { get; init; }

    public required BackendVisionCapability BackendCapability { get; init; }

    public required ProjectorCompatibility ProjectorCompatibility { get; init; }

    /// <summary>How the projector compatibility was established, or null.</summary>
    public string? CompatibilityEvidence { get; init; }

    public required VisionCapabilityState State { get; init; }

    /// <summary>The Enable Vision checkbox is editable only in the Supported state.</summary>
    public bool IsVisionToggleEnabled => State == VisionCapabilityState.Supported;

    /// <summary>
    /// The selected model's verified GGUF block count, when the model metadata
    /// is available. This is slider guidance only: it is never an offload
    /// default, a backend limit or a settings value. Null means unavailable.
    /// </summary>
    public int? ModelBlockCount { get; init; }

    /// <summary>Human-readable explanation of the current state.</summary>
    public required string StatusText { get; init; }
}

/// <summary>
/// Reads the key-value metadata section of a GGUF file (format version 2 or 3)
/// to establish model capability from real metadata rather than file names.
/// Only the header and metadata section are read; tensor data is skipped.
/// </summary>
public static class GGUFMetadataReader
{
    /// <summary>GGUF magic bytes "GGUF" as a little-endian uint32.</summary>
    private const uint GgufMagic = 0x46554747;

    private const int MaximumKeyValueCount = 1_000_000;
    private const long MaximumStringLength = 4L * 1024 * 1024;

    /// <summary>
    /// Attempts to read model capability metadata from a GGUF file. Returns
    /// null when the file is missing, unreadable, not a GGUF file or uses an
    /// unsupported layout version; callers must treat null as "capability not
    /// verified", never as text-only.
    /// </summary>
    public static GGUFModelMetadata? TryRead(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new BinaryReader(stream);

            if (reader.ReadUInt32() != GgufMagic)
            {
                return null;
            }

            var version = reader.ReadUInt32();
            if (version is < 2 or > 3)
            {
                // Version 1 has no key-value metadata section; refuse rather
                // than misreport capability.
                return null;
            }

            ReadUInt64(reader); // tensor count (not needed for capability)
            var keyValueCount = ReadUInt64(reader);
            if (keyValueCount > MaximumKeyValueCount)
            {
                return null;
            }

            string? architecture = null;
            // Conflicting general.architecture declarations make the block
            // count ambiguous. Once a conflict has been observed the flag is
            // sticky: subsequent declarations, including repeated identical
            // ones, cannot clear it. The Architecture property itself keeps
            // the original last-string assignment behaviour.
            var ambiguousArchitecture = false;
            string? generalType = null;
            string? generalName = null;
            string? baseName = null;
            string? projectorType = null;
            bool? hasVisionEncoder = null;
            long? projectionDimension = null;
            var visionIndicatorKeys = 0;

            // Architecture-specific transformer block count candidates. The
            // "<architecture>.block_count" key may appear before or after
            // general.architecture, so every candidate is collected here and
            // resolved by exact key match once the architecture is known.
            // Non-integer values under a candidate key are captured as
            // invalid evidence rather than silently ignored, so that a valid
            // integer combined with an invalid value under the identical key
            // is treated as ambiguous.
            var blockCountCandidates = new List<(string Key, long Value, bool Valid)>();

            for (ulong i = 0; i < keyValueCount; i++)
            {
                var key = ReadString(reader);
                var type = reader.ReadUInt32();

                // Every vision-related key counts, whether or not its value is
                // captured individually below.
                if (IsVisionIndicatorKey(key))
                {
                    visionIndicatorKeys++;
                }

                // Capture "*.block_count" candidates of every type; resolution
                // against the exact architecture happens after the loop.
                if (key.EndsWith(".block_count", StringComparison.Ordinal))
                {
                    if (type is 0 or 1 or 2 or 3 or 4 or 5 or 10 or 11)
                    {
                        blockCountCandidates.Add((key, ReadBlockCountCandidate(reader, type), true));
                    }
                    else
                    {
                        blockCountCandidates.Add((key, 0, false));
                        SkipValue(reader, type);
                    }
                    continue;
                }

                // Capture the identity and projector evidence keys that
                // establish model capability and projector compatibility.
                if (type == GgufTypeString)
                {
                    switch (key)
                    {
                        case "general.architecture":
                            var declaredArchitecture = ReadStringValue(reader, type);
                            if (architecture is not null
                                && !string.Equals(architecture, declaredArchitecture, StringComparison.Ordinal))
                            {
                                ambiguousArchitecture = true;
                            }
                            // The original reader assigned every encountered
                            // declaration to Architecture; keep that
                            // last-string behaviour for existing consumers.
                            architecture = declaredArchitecture;
                            continue;
                        case "general.type":
                            generalType = ReadStringValue(reader, type);
                            continue;
                        case "general.name":
                            generalName = ReadStringValue(reader, type);
                            continue;
                        case "general.basename":
                            baseName = ReadStringValue(reader, type);
                            continue;
                        case "clip.projector_type":
                            projectorType = ReadStringValue(reader, type);
                            continue;
                    }
                }
                else if (type == GgufTypeBoolean && string.Equals(key, "clip.has_vision_encoder", StringComparison.Ordinal))
                {
                    hasVisionEncoder = reader.ReadBoolean();
                    continue;
                }
                else if (string.Equals(key, "clip.vision.projection_dim", StringComparison.Ordinal)
                         && type is 4 or 5 or 10 or 11)
                {
                    // Scalar integer dimensions are captured; array values are
                    // skipped by the generic path below.
                    projectionDimension = type is 4 or 5 ? reader.ReadInt32() : (long)ReadUInt64(reader);
                    continue;
                }

                SkipValue(reader, type);
            }

            return new GGUFModelMetadata
            {
                FilePath = path,
                Version = (int)version,
                Architecture = architecture,
                BlockCount = ambiguousArchitecture
                    ? null
                    : ResolveBlockCount(architecture, generalType, blockCountCandidates),
                Type = generalType,
                Name = generalName,
                Basename = baseName,
                HasVisionEncoder = hasVisionEncoder,
                ProjectorType = projectorType,
                ProjectionDimension = projectionDimension,
                VisionIndicatorKeyCount = visionIndicatorKeys,
                HasVisionIndicators = visionIndicatorKeys > 0,
            };
        }
        catch (Exception e) when (e is IOException or EndOfStreamException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private const uint GgufTypeString = 8;
    private const uint GgufTypeBoolean = 7;

    /// <summary>
    /// Resolves the transformer block count from the captured candidates:
    /// only the exact "&lt;architecture&gt;.block_count" key of the declared
    /// general.architecture is considered. Zero, negative, overflowing,
    /// mixed-type and ambiguous (conflicting) values are treated as
    /// unavailable; a confirmed projector (general.type = mmproj) never
    /// provides text-model guidance; the value is never invented from other
    /// metadata.
    /// </summary>
    private static int? ResolveBlockCount(string? architecture, string? generalType, List<(string Key, long Value, bool Valid)> candidates)
    {
        // A confirmed multimodal projector must never provide a text model's
        // offload guidance. Genuine multimodal language models declare a
        // non-mmproj general.type and are unaffected.
        if (string.Equals(generalType, "mmproj", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (string.IsNullOrEmpty(architecture) || candidates.Count == 0)
        {
            return null;
        }

        var expectedKey = architecture + ".block_count";
        var matching = candidates
            .Where(candidate => string.Equals(candidate.Key, expectedKey, StringComparison.Ordinal))
            .ToList();

        // A valid integer combined with an invalid value under the identical
        // key is ambiguous and therefore unavailable. Invalid candidates of
        // unrelated architectures never reach this point.
        if (matching.Any(candidate => !candidate.Valid))
        {
            return null;
        }

        var distinct = matching.Select(candidate => candidate.Value).Distinct().ToList();

        return distinct.Count == 1 && distinct[0] is > 0 and <= int.MaxValue
            ? (int)distinct[0]
            : null;
    }

    /// <summary>
    /// Reads an integer-typed block-count candidate value. Signed types keep
    /// their sign; unsigned 64-bit values are widened unchecked so that values
    /// beyond the signed range surface as negative and are rejected as
    /// unavailable rather than silently clamped.
    /// </summary>
    private static long ReadBlockCountCandidate(BinaryReader reader, uint type) => type switch
    {
        0 => reader.ReadByte(),
        1 => reader.ReadSByte(),
        2 => reader.ReadUInt16(),
        3 => reader.ReadInt16(),
        4 => reader.ReadUInt32(),
        5 => reader.ReadInt32(),
        _ => unchecked((long)ReadUInt64(reader)), // types 10 (u64) and 11 (i64)
    };

    private static bool IsVisionIndicatorKey(string key) =>
        key.StartsWith("clip.", StringComparison.OrdinalIgnoreCase)
        || key.StartsWith("vision.", StringComparison.OrdinalIgnoreCase)
        || key.Contains("mmproj", StringComparison.OrdinalIgnoreCase)
        || key.Contains("projector", StringComparison.OrdinalIgnoreCase);

    private static ulong ReadUInt64(BinaryReader reader)
    {
        // Read as two UInt32 halves to stay compatible across reader versions.
        var low = reader.ReadUInt32();
        var high = reader.ReadUInt32();
        return ((ulong)high << 32) | low;
    }

    private static string ReadString(BinaryReader reader)
    {
        var length = (long)ReadUInt64(reader);
        if (length < 0 || length > MaximumStringLength)
        {
            throw new EndOfStreamException("GGUF string length exceeds the safety limit.");
        }

        if (length == 0)
        {
            return string.Empty;
        }

        // GGUF strings are UTF-8 encoded and length-prefixed in bytes.
        // BinaryReader.ReadChars consumes two bytes per character, so the raw
        // bytes must be read and decoded explicitly.
        var bytes = reader.ReadBytes(unchecked((int)length));
        if (bytes.LongLength != length)
        {
            throw new EndOfStreamException("GGUF string is truncated.");
        }

        return Encoding.UTF8.GetString(bytes);
    }

    /// <summary>
    /// Reads a metadata value of the given type. Only string values are
    /// materialised; every other type is consumed and discarded.
    /// </summary>
    private static string? ReadStringValue(BinaryReader reader, uint type)
    {
        if (type == GgufTypeString)
        {
            return ReadString(reader);
        }

        SkipValue(reader, type);
        return null;
    }

    private static void SkipValue(BinaryReader reader, uint type)
    {
        switch (type)
        {
            case 0: reader.ReadByte(); return;
            case 1: reader.ReadSByte(); return;
            case 2: reader.ReadUInt16(); return;
            case 3: reader.ReadInt16(); return;
            case 4: reader.ReadUInt32(); return;
            case 5: reader.ReadInt32(); return;
            case 6: reader.ReadSingle(); return;
            case 7: reader.ReadBoolean(); return;
            case 8: ReadString(reader); return;
            case 9: SkipArray(reader); return;
            case 10: ReadUInt64(reader); return;
            case 11: ReadUInt64(reader); return;
            case 12: reader.ReadDouble(); return;
            default: throw new EndOfStreamException($"Unsupported GGUF metadata type {type}.");
        }
    }

    private static void SkipArray(BinaryReader reader)
    {
        var elementType = reader.ReadUInt32();
        var length = (long)ReadUInt64(reader);
        if (length < 0)
        {
            throw new EndOfStreamException("GGUF array length is negative.");
        }

        for (long i = 0; i < length; i++)
        {
            SkipValue(reader, elementType);
        }
    }
}

/// <summary>Model capability information extracted from GGUF file metadata.</summary>
public sealed record GGUFModelMetadata
{
    public required string FilePath { get; init; }

    public int Version { get; init; }

    /// <summary>
    /// The general.architecture metadata value, when present. When the
    /// metadata declares the key more than once, the last declaration wins
    /// (the original assignment behaviour); duplicate declarations affect
    /// only <see cref="BlockCount"/>, never this property.
    /// </summary>
    public string? Architecture { get; init; }

    /// <summary>
    /// The transformer block count, from the exact
    /// "&lt;architecture&gt;.block_count" metadata key, when present and
    /// valid (positive, non-overflowing, unambiguous). Null means unverified;
    /// it is guidance for a future slider maximum, never an offload default,
    /// a backend limit or a settings value.
    /// </summary>
    public int? BlockCount { get; init; }

    /// <summary>The general.type metadata value, when present (e.g. "model", "mmproj").</summary>
    public string? Type { get; init; }

    /// <summary>The general.name metadata value, when present.</summary>
    public string? Name { get; init; }

    /// <summary>The general.basename metadata value, when present.</summary>
    public string? Basename { get; init; }

    /// <summary>clip.has_vision_encoder, when present.</summary>
    public bool? HasVisionEncoder { get; init; }

    /// <summary>clip.projector_type, when present.</summary>
    public string? ProjectorType { get; init; }

    /// <summary>clip.vision.projection_dim scalar value, when present.</summary>
    public long? ProjectionDimension { get; init; }

    /// <summary>Number of vision-related metadata keys (clip.*, vision.*, projector-related).</summary>
    public int VisionIndicatorKeyCount { get; init; }

    public bool HasVisionIndicators { get; init; }
}

/// <summary>
/// Assesses the vision support of the currently configured backend executable.
/// Only backend family evidence is available locally: a llama.cpp-family
/// executable name is treated as potentially vision-capable but explicitly
/// unverified until live verification on the deployment machine.
/// </summary>
public static class BackendCapabilityProbe
{
    /// <summary>
    /// Assesses backend vision capability from the configured backend path.
    /// An empty path yields <see cref="BackendVisionCapability.Unknown"/>; a
    /// non-llama.cpp executable name yields
    /// <see cref="BackendVisionCapability.Unsupported"/>.
    /// </summary>
    public static BackendVisionCapability Assess(string? backendPath)
    {
        if (string.IsNullOrWhiteSpace(backendPath))
        {
            return BackendVisionCapability.Unknown;
        }

        var executableName = System.IO.Path.GetFileName(backendPath.Trim());
        return executableName.Contains("llama", StringComparison.OrdinalIgnoreCase)
            ? BackendVisionCapability.SupportedUnverified
            : BackendVisionCapability.Unsupported;
    }

    /// <summary>
    /// True when the configured backend is treated as accepting the explicit
    /// projector control arguments (--mmproj / --no-mmproj). Only llama.cpp-
    /// family executables qualify; the installed deployment backend's argument
    /// availability was verified via --help. Other backend builds are never
    /// assumed to support these arguments, so unknown backends receive none.
    /// </summary>
    public static bool SupportsProjectorArguments(string? backendPath) =>
        Assess(backendPath) == BackendVisionCapability.SupportedUnverified;
}

/// <summary>
/// Discovers existing multimodal projector files (file names containing
/// "mmproj") in configurable model library directories. Files renamed with a
/// ".disabled" suffix are excluded from selection; discovery may optionally
/// enumerate them solely as capability evidence. Projector files are only ever
/// read and referenced, never moved, renamed or deleted.
/// </summary>
public sealed class MultimodalProjectorDiscovery
{
    /// <summary>True for existing multimodal projector file names.</summary>
    public static bool IsProjectorFileName(string fileName, bool includeDisabled = false) =>
        fileName.Contains("mmproj", StringComparison.OrdinalIgnoreCase)
        && (fileName.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase)
            || (includeDisabled && fileName.EndsWith(".gguf.disabled", StringComparison.OrdinalIgnoreCase)));

    /// <summary>
    /// Recursively discovers multimodal projector files in the given
    /// directories. Missing or unreadable directories are skipped. Disabled
    /// (".gguf.disabled") projector files are excluded unless
    /// <paramref name="includeDisabled"/> is true, which is used only to read
    /// capability evidence — disabled files are never selected for loading.
    /// </summary>
    public IReadOnlyList<GGUFModelInfo> Discover(IReadOnlyList<string> directories, bool includeDisabled = false)
    {
        ArgumentNullException.ThrowIfNull(directories);

        var results = new List<GGUFModelInfo>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var directory in directories)
        {
            if (string.IsNullOrWhiteSpace(directory) || !System.IO.Directory.Exists(directory))
            {
                continue;
            }

            try
            {
                foreach (var file in System.IO.Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
                {
                    var fileName = System.IO.Path.GetFileName(file);
                    if (!IsProjectorFileName(fileName, includeDisabled) || !seen.Add(file))
                    {
                        continue;
                    }

                    long size;
                    try
                    {
                        size = new System.IO.FileInfo(file).Length;
                    }
                    catch (IOException)
                    {
                        size = 0;
                    }

                    results.Add(new GGUFModelInfo
                    {
                        FilePath = file,
                        SizeBytes = size,
                        IsMock = false,
                        Quantisation = GGUFFileNames.ExtractQuantisation(fileName),
                    });
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Unreadable directories are skipped; discovery continues.
            }
        }

        results.Sort(static (a, b) => string.Compare(a.FilePath, b.FilePath, StringComparison.OrdinalIgnoreCase));
        return results;
    }
}

/// <summary>
/// Evaluates whether vision can be enabled for the current model/backend/
/// projector combination, using GGUF metadata as the primary evidence and
/// file-name patterns only as corroborating fallback evidence. Unknown model
/// capability is never classified as text-only.
/// </summary>
public sealed class VisionCapabilityEvaluator
{
    /// <summary>
    /// Architectures positively known to be text-only. Matching is exact, so
    /// an entire model family is never classified text-only by prefix: derived
    /// or multimodal architectures (qwen2vl, qwen35, qwen4exp, ...) must be
    /// positively identified through vision metadata or associated projector
    /// evidence. Anything not positively identified stays Unknown; unknown
    /// capability never implies text-only.
    /// </summary>
    private static readonly HashSet<string> KnownTextOnlyArchitectures = new(StringComparer.OrdinalIgnoreCase)
    {
        "llama", "qwen2", "qwen3", "gemma", "phi2", "phi3",
    };

    private readonly Func<string, GGUFModelMetadata?> _metadataReader;
    private readonly Func<string, bool> _fileExists;

    public VisionCapabilityEvaluator(
        Func<string, GGUFModelMetadata?>? metadataReader = null,
        Func<string, bool>? fileExists = null)
    {
        _metadataReader = metadataReader ?? GGUFMetadataReader.TryRead;
        _fileExists = fileExists ?? File.Exists;
    }

    /// <summary>
    /// Assesses the vision capability state for the given configuration.
    /// <paramref name="associatedProjectorPaths"/> carries candidate projector
    /// files discovered in the configured model search directories (possibly
    /// including ".gguf.disabled" files); they are used solely as capability
    /// evidence and are never selected for loading here.
    /// </summary>
    public VisionAssessment Assess(
        string? modelPath,
        string? backendPath,
        string? projectorPath,
        IReadOnlyList<string>? associatedProjectorPaths = null)
    {
        var metadata = string.IsNullOrWhiteSpace(modelPath) ? null : _metadataReader(modelPath!);
        var backendCapability = BackendCapabilityProbe.Assess(backendPath);

        var modelCapability = ClassifyModelCapability(metadata);
        var capabilityEvidence = EvidenceForCapability(metadata, modelCapability);

        // Associated-projector capability evidence: a model whose metadata does
        // not establish capability can still be positively vision-capable when
        // an identity-matching projector exists for it (including one disabled
        // with a ".disabled" suffix).
        if (modelCapability == ModelVisionCapability.Unknown)
        {
            var associatedEvidence = AssociatedProjectorEvidence(metadata, modelPath, associatedProjectorPaths);
            if (associatedEvidence is not null)
            {
                modelCapability = ModelVisionCapability.VisionCapable;
                capabilityEvidence = associatedEvidence;
            }
        }

        var (compatibility, compatibilityEvidence) = ClassifyProjectorCompatibility(
            metadata, modelPath, projectorPath, modelCapability);

        // Capability promotion: an unknown-capability model whose selected
        // projector file name positively matches the model identity is treated
        // as vision-capable on that concrete evidence.
        if (modelCapability == ModelVisionCapability.Unknown && compatibility == ProjectorCompatibility.Compatible)
        {
            modelCapability = ModelVisionCapability.VisionCapable;
            capabilityEvidence = compatibilityEvidence;
        }

        var state = ResolveState(modelCapability, backendCapability, compatibility);

        return new VisionAssessment
        {
            ModelCapability = modelCapability,
            CapabilityEvidence = capabilityEvidence,
            BackendCapability = backendCapability,
            ProjectorCompatibility = compatibility,
            CompatibilityEvidence = compatibilityEvidence,
            State = state,
            StatusText = BuildStatusText(state),

            // Reuse the single metadata read already performed above rather
            // than reading the model header a second time for the offload
            // slider range.
            ModelBlockCount = metadata?.BlockCount,
        };
    }

    /// <summary>
    /// Assesses compatibility of a specific projector file with the selected
    /// model, for screening discovered projector candidates.
    /// </summary>
    public ProjectorCompatibility AssessProjectorCompatibility(string? modelPath, string? projectorPath)
    {
        var metadata = string.IsNullOrWhiteSpace(modelPath) ? null : _metadataReader(modelPath!);
        var capability = ClassifyModelCapability(metadata);
        var (compatibility, _) = ClassifyProjectorCompatibility(metadata, modelPath, projectorPath, capability);
        return compatibility;
    }

    private static ModelVisionCapability ClassifyModelCapability(GGUFModelMetadata? metadata)
    {
        if (metadata is null)
        {
            return ModelVisionCapability.Unknown;
        }

        if (metadata.HasVisionIndicators || IsVisionArchitecture(metadata.Architecture))
        {
            return ModelVisionCapability.VisionCapable;
        }

        if (!string.IsNullOrWhiteSpace(metadata.Architecture)
            && KnownTextOnlyArchitectures.Contains(metadata.Architecture!))
        {
            return ModelVisionCapability.TextOnlyConfirmed;
        }

        return ModelVisionCapability.Unknown;
    }

    private static bool IsVisionArchitecture(string? architecture)
    {
        if (string.IsNullOrWhiteSpace(architecture))
        {
            return false;
        }

        // Vision-language architectures consistently contain a "vl" token
        // (qwen2vl, qwen25vl, qwen3vl, internvl, ...); match conservatively.
        var normalized = architecture!.ToLowerInvariant();
        return normalized.Contains("vl", StringComparison.Ordinal)
            || normalized.Contains("llava", StringComparison.Ordinal)
            || normalized.Contains("pixtral", StringComparison.Ordinal)
            || normalized.Contains("mllama", StringComparison.Ordinal);
    }

    private static string? EvidenceForCapability(GGUFModelMetadata? metadata, ModelVisionCapability capability)
    {
        if (capability == ModelVisionCapability.Unknown)
        {
            return null;
        }

        if (metadata is null)
        {
            return null;
        }

        return string.IsNullOrWhiteSpace(metadata.Architecture)
            ? "GGUF metadata vision indicators"
            : "GGUF metadata architecture: " + metadata.Architecture;
    }

    private (ProjectorCompatibility Compatibility, string? Evidence) ClassifyProjectorCompatibility(
        GGUFModelMetadata? modelMetadata,
        string? modelPath,
        string? projectorPath,
        ModelVisionCapability modelCapability)
    {
        if (modelCapability == ModelVisionCapability.TextOnlyConfirmed)
        {
            return (ProjectorCompatibility.NotApplicable, null);
        }

        if (string.IsNullOrWhiteSpace(projectorPath))
        {
            return (ProjectorCompatibility.NotSelected, null);
        }

        if (!_fileExists(projectorPath!))
        {
            return (ProjectorCompatibility.Missing, null);
        }

        var projectorMetadata = _metadataReader(projectorPath!);

        if (projectorMetadata is not null)
        {
            // A genuine multimodal projector declares itself through
            // general.type, a vision-encoder flag or a projector type.
            var declaresProjector =
                string.Equals(projectorMetadata.Type, "mmproj", StringComparison.OrdinalIgnoreCase)
                || projectorMetadata.HasVisionEncoder == true
                || !string.IsNullOrWhiteSpace(projectorMetadata.ProjectorType);

            if (!declaresProjector)
            {
                return (ProjectorCompatibility.Incompatible,
                    "GGUF metadata: the file does not declare multimodal projector metadata (general.type, vision encoder or projector type).");
            }

            // Projector architectures are not model-identifying: real
            // multimodal projectors all report architecture "clip" while their
            // main models report qwen35, qwen4exp, ... Identity metadata
            // (general.basename / general.name) is the reliable evidence.
            var modelIdentity = IdentityOf(modelMetadata);
            var projectorIdentity = IdentityOf(projectorMetadata);
            if (modelIdentity is { Length: > 0 } && projectorIdentity is { Length: > 0 })
            {
                return string.Equals(modelIdentity, projectorIdentity, StringComparison.OrdinalIgnoreCase)
                    ? (ProjectorCompatibility.Compatible,
                        "Identity metadata: projector belongs to the selected model ('" + projectorIdentity + "').")
                    : (ProjectorCompatibility.Incompatible,
                        "Identity metadata: projector belongs to '" + projectorIdentity
                        + "' but the selected model is '" + modelIdentity + "'.");
            }
        }

        // Name-pattern fallback: only file evidence is available.
        if (MatchesModelIdentity(projectorPath!, modelPath))
        {
            return (ProjectorCompatibility.Compatible, "File name pattern: projector name matches the model identity.");
        }

        return (ProjectorCompatibility.Unverified, null);
    }

    /// <summary>
    /// The model identity carried by GGUF identity metadata: the basename when
    /// present, otherwise the display name.
    /// </summary>
    private static string? IdentityOf(GGUFModelMetadata? metadata) =>
        !string.IsNullOrWhiteSpace(metadata?.Basename) ? metadata!.Basename!.Trim()
        : string.IsNullOrWhiteSpace(metadata?.Name) ? null
        : metadata!.Name!.Trim();

    /// <summary>
    /// Returns capability evidence when one of the candidate projector files
    /// positively belongs to the selected model: identity metadata must match,
    /// or (when identity metadata is unavailable on either side) the file-name
    /// identity must match. Disabled (".gguf.disabled") candidates count as
    /// evidence but are never selectable.
    /// </summary>
    private string? AssociatedProjectorEvidence(
        GGUFModelMetadata? modelMetadata,
        string? modelPath,
        IReadOnlyList<string>? candidateProjectorPaths)
    {
        if (candidateProjectorPaths is null)
        {
            return null;
        }

        var modelIdentity = IdentityOf(modelMetadata);

        foreach (var candidate in candidateProjectorPaths)
        {
            if (string.IsNullOrWhiteSpace(candidate) || !_fileExists(candidate!))
            {
                continue;
            }

            var candidateMetadata = _metadataReader(candidate!);

            if (candidateMetadata is not null)
            {
                var declaresProjector =
                    string.Equals(candidateMetadata.Type, "mmproj", StringComparison.OrdinalIgnoreCase)
                    || candidateMetadata.HasVisionEncoder == true
                    || !string.IsNullOrWhiteSpace(candidateMetadata.ProjectorType)
                    || candidateMetadata.HasVisionIndicators;

                if (!declaresProjector)
                {
                    continue;
                }

                var candidateIdentity = IdentityOf(candidateMetadata);
                if (modelIdentity is { Length: > 0 } && candidateIdentity is { Length: > 0 })
                {
                    if (string.Equals(modelIdentity, candidateIdentity, StringComparison.OrdinalIgnoreCase))
                    {
                        return "Associated projector '" + System.IO.Path.GetFileName(candidate)
                            + "' declares a vision encoder for model identity '" + candidateIdentity + "'.";
                    }

                    // A different identity is not evidence for this model.
                    continue;
                }
            }

            if (MatchesModelIdentity(candidate!, modelPath))
            {
                return "File name identity: associated projector '" + System.IO.Path.GetFileName(candidate)
                    + "' matches the selected model.";
            }
        }

        return null;
    }

    /// <summary>
    /// True when the projector file name contains the model's identity tokens
    /// (the model file name without extension and without its quantisation
    /// label), e.g. mmproj-Qwen4-35B-A3B-BF16.gguf for
    /// Qwen4-35B-A3B-Q4_K_M.gguf.
    /// </summary>
    internal static bool MatchesModelIdentity(string projectorPath, string? modelPath)
    {
        if (string.IsNullOrWhiteSpace(modelPath) || string.IsNullOrWhiteSpace(projectorPath))
        {
            return false;
        }

        var projectorName = System.IO.Path.GetFileName(projectorPath);
        var modelStem = System.IO.Path.GetFileNameWithoutExtension(modelPath!);

        // Strip the quantisation label so Qwen4-35B-A3B-Q4_K_M and
        // mmproj-Qwen4-35B-A3B-BF16 match on the shared identity.
        var quantisation = GGUFFileNames.ExtractQuantisation(modelStem);
        if (quantisation is not null)
        {
            modelStem = modelStem.Replace(quantisation, string.Empty, StringComparison.OrdinalIgnoreCase)
                .Trim('-', '_', ' ', '.');
        }

        return modelStem.Length > 0
            && projectorName.Contains(modelStem, StringComparison.OrdinalIgnoreCase);
    }

    private static VisionCapabilityState ResolveState(
        ModelVisionCapability modelCapability,
        BackendVisionCapability backendCapability,
        ProjectorCompatibility compatibility)
    {
        return modelCapability switch
        {
            ModelVisionCapability.TextOnlyConfirmed => VisionCapabilityState.NotApplicable,
            ModelVisionCapability.Unknown => VisionCapabilityState.CapabilityNotVerified,
            _ => backendCapability switch
            {
                BackendVisionCapability.Unsupported => VisionCapabilityState.BackendUnsupported,
                BackendVisionCapability.Unknown => VisionCapabilityState.BackendCapabilityUnverified,
                BackendVisionCapability.SupportedUnverified => compatibility == ProjectorCompatibility.Compatible
                    ? VisionCapabilityState.Supported
                    : VisionCapabilityState.ProjectorRequired,
                _ => VisionCapabilityState.CapabilityNotVerified,
            },
        };
    }

    /// <summary>
    /// Builds the concise capability status. Evidence details are reported
    /// separately through the projector compatibility text, and the manual
    /// restart notice is a separate UI element.
    /// </summary>
    private static string BuildStatusText(VisionCapabilityState state)
    {
        return state switch
        {
            VisionCapabilityState.NotApplicable =>
                "Not applicable — the selected model is confirmed text-only.",
            VisionCapabilityState.Supported =>
                "Vision supported — a compatible multimodal projector is selected.",
            VisionCapabilityState.ProjectorRequired =>
                "Vision capable — select or discover a compatible multimodal projector to enable vision.",
            VisionCapabilityState.BackendUnsupported =>
                "Backend unsupported — the configured backend is not a llama.cpp-family backend.",
            VisionCapabilityState.BackendCapabilityUnverified =>
                "Backend capability not verified — configure a llama.cpp backend executable first.",
            _ => "Capability not verified — the selected model's metadata does not establish its vision capability.",
        };
    }
}