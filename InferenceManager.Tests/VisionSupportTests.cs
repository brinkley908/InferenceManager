using System.Text;
using InferenceManager.Core;
using InferenceManager.Infrastructure.Linux;
using InferenceManager.UI;
using InferenceManager.UI.ViewModels;
using Xunit;

namespace InferenceManager.Tests;

/// <summary>
/// Focused regression tests for configurable vision support: capability
/// classification, projector discovery and compatibility, launch argument
/// construction, pre-launch validation, settings persistence and the manual
/// restart requirement. Tests exercise real behaviour (synthetic GGUF files,
/// real discovery and evaluation logic), not merely UI property existence.
/// </summary>
public sealed class VisionSupportTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "InferenceManagerVision-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch (IOException)
        {
            // Best-effort cleanup.
        }
    }

    private string FilePath(string name)
    {
        Directory.CreateDirectory(_directory);
        return Path.Combine(_directory, name);
    }

    /// <summary>
    /// Writes a minimal but structurally valid synthetic GGUF v3 file whose
    /// key-value metadata section carries the supplied general.* and clip.*
    /// metadata. Only the header and metadata section are written; the
    /// capability reader never needs tensor data. Mirrors the real AIGEN10
    /// metadata shape: main models carry general.type/basename/architecture,
    /// projectors carry general.type=mmproj, clip.has_vision_encoder,
    /// clip.projector_type and clip.vision.projection_dim.
    /// </summary>
    private string WriteSyntheticGguf(
        string name,
        string? architecture,
        string? type = null,
        string? basename = null,
        bool hasVisionEncoder = false,
        string? projectorType = null,
        ulong projectionDimension = 0,
        string? directory = null)
    {
        var path = directory is null ? FilePath(name) : Path.Combine(directory, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);

        void WriteUInt64(ulong value)
        {
            writer.Write((uint)(value & 0xFFFFFFFFUL));
            writer.Write((uint)(value >> 32));
        }

        void WriteKeyValue(string key, uint type, Action writeValue)
        {
            var keyBytes = Encoding.UTF8.GetBytes(key);
            WriteUInt64((ulong)keyBytes.Length);
            writer.Write(keyBytes);
            writer.Write(type);
            writeValue();
        }

        void WriteStringValue(string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            WriteUInt64((ulong)bytes.Length);
            writer.Write(bytes);
        }

        writer.Write(0x46554747u); // magic "GGUF"
        writer.Write(3u);          // format version
        WriteUInt64(0);            // tensor count (unused by the reader)

        var entries = 1 // general.name
            + (architecture is null ? 0 : 1)
            + (type is null ? 0 : 1)
            + (basename is null ? 0 : 1)
            + (hasVisionEncoder ? 1 : 0)
            + (projectorType is null ? 0 : 1)
            + (projectionDimension > 0 ? 1 : 0);
        WriteUInt64((ulong)entries);

        WriteKeyValue("general.name", 8, () => WriteStringValue("synthetic"));
        if (architecture is not null)
        {
            WriteKeyValue("general.architecture", 8, () => WriteStringValue(architecture));
        }
        if (type is not null)
        {
            WriteKeyValue("general.type", 8, () => WriteStringValue(type));
        }
        if (basename is not null)
        {
            WriteKeyValue("general.basename", 8, () => WriteStringValue(basename));
        }
        if (hasVisionEncoder)
        {
            WriteKeyValue("clip.has_vision_encoder", 7, () => writer.Write(true));
        }
        if (projectorType is not null)
        {
            WriteKeyValue("clip.projector_type", 8, () => WriteStringValue(projectorType));
        }
        if (projectionDimension > 0)
        {
            WriteKeyValue("clip.vision.projection_dim", 4, () => writer.Write((uint)projectionDimension));
        }

        return path;
    }

    private static VisionCapabilityEvaluator FakeEvaluator(
        IDictionary<string, GGUFModelMetadata?> metadata,
        ISet<string> existingFiles) =>
        new(
            metadataReader: path => metadata.TryGetValue(path, out var value) ? value : null,
            fileExists: existingFiles.Contains);

    private static GGUFModelMetadata Metadata(
        string path,
        string? architecture,
        bool visionKeys = false,
        string? type = null,
        string? basename = null,
        bool hasVisionEncoder = false) => new()
    {
        FilePath = path,
        Version = 3,
        Architecture = architecture,
        Type = type,
        Basename = basename,
        HasVisionEncoder = hasVisionEncoder,
        VisionIndicatorKeyCount = visionKeys ? 1 : 0,
        HasVisionIndicators = visionKeys,
    };

    // ---------------------------------------------------------------
    // Capability classification (behaviour table)
    // ---------------------------------------------------------------

    [Fact]
    public void ConfirmedTextOnlyModel_ToggleDisabledAndProjectorNotApplicable()
    {
        var evaluator = FakeEvaluator(
            new Dictionary<string, GGUFModelMetadata?> { ["/models/text.gguf"] = Metadata("/models/text.gguf", "qwen2") },
            new HashSet<string>(StringComparer.Ordinal));

        var assessment = evaluator.Assess("/models/text.gguf", "/opt/llama.cpp/llama-server", null);

        Assert.Equal(ModelVisionCapability.TextOnlyConfirmed, assessment.ModelCapability);
        Assert.Equal(VisionCapabilityState.NotApplicable, assessment.State);
        Assert.Equal(ProjectorCompatibility.NotApplicable, assessment.ProjectorCompatibility);
        Assert.False(assessment.IsVisionToggleEnabled);
    }

    [Fact]
    public void VisionCapableModel_WithoutProjector_RequiresCompatibleProjector()
    {
        var evaluator = FakeEvaluator(
            new Dictionary<string, GGUFModelMetadata?> { ["/models/vl.gguf"] = Metadata("/models/vl.gguf", "qwen2vl") },
            new HashSet<string>(StringComparer.Ordinal));

        var assessment = evaluator.Assess("/models/vl.gguf", "/opt/llama.cpp/llama-server", null);

        Assert.Equal(ModelVisionCapability.VisionCapable, assessment.ModelCapability);
        Assert.Equal(VisionCapabilityState.ProjectorRequired, assessment.State);
        Assert.False(assessment.IsVisionToggleEnabled);
    }

    [Fact]
    public void VisionCapableModel_WithCompatibleProjector_ToggleEnabled()
    {
        // Real fixture shape: model basename Qwen_Qwen3.5, projector is a
        // clip/mmproj file carrying the same identity metadata.
        var existing = new HashSet<string>(StringComparer.Ordinal) { "/models/mmproj.gguf" };
        var evaluator = FakeEvaluator(
            new Dictionary<string, GGUFModelMetadata?>
            {
                ["/models/vl.gguf"] = Metadata("/models/vl.gguf", "qwen35", type: "model", basename: "Qwen_Qwen3.5"),
                ["/models/mmproj.gguf"] = Metadata("/models/mmproj.gguf", "clip", type: "mmproj", basename: "Qwen_Qwen3.5", hasVisionEncoder: true),
            },
            existing);

        var assessment = evaluator.Assess("/models/vl.gguf", "/opt/llama.cpp/llama-server", "/models/mmproj.gguf");

        Assert.Equal(VisionCapabilityState.Supported, assessment.State);
        Assert.True(assessment.IsVisionToggleEnabled);
        Assert.Equal(ProjectorCompatibility.Compatible, assessment.ProjectorCompatibility);
    }

    [Fact]
    public void UnknownModelCapability_IsNeverClassifiedAsTextOnly()
    {
        // No metadata at all: capability must stay Unknown, never text-only.
        var evaluator = FakeEvaluator(
            new Dictionary<string, GGUFModelMetadata?>(),
            new HashSet<string>(StringComparer.Ordinal));

        var assessment = evaluator.Assess("/models/unknown.gguf", "/opt/llama.cpp/llama-server", null);

        Assert.Equal(ModelVisionCapability.Unknown, assessment.ModelCapability);
        Assert.Equal(VisionCapabilityState.CapabilityNotVerified, assessment.State);
        Assert.False(assessment.IsVisionToggleEnabled);
    }

    [Fact]
    public void UnsupportedBackend_StateBackendUnsupported()
    {
        var evaluator = FakeEvaluator(
            new Dictionary<string, GGUFModelMetadata?> { ["/models/vl.gguf"] = Metadata("/models/vl.gguf", "qwen2vl") },
            new HashSet<string>(StringComparer.Ordinal));

        var assessment = evaluator.Assess("/models/vl.gguf", "/opt/exotic-backend", null);

        Assert.Equal(BackendVisionCapability.Unsupported, assessment.BackendCapability);
        Assert.Equal(VisionCapabilityState.BackendUnsupported, assessment.State);
        Assert.False(assessment.IsVisionToggleEnabled);
    }

    [Fact]
    public void MissingBackend_StateBackendCapabilityUnverified()
    {
        var evaluator = FakeEvaluator(
            new Dictionary<string, GGUFModelMetadata?> { ["/models/vl.gguf"] = Metadata("/models/vl.gguf", "qwen2vl") },
            new HashSet<string>(StringComparer.Ordinal));

        var assessment = evaluator.Assess("/models/vl.gguf", null, null);

        Assert.Equal(BackendVisionCapability.Unknown, assessment.BackendCapability);
        Assert.Equal(VisionCapabilityState.BackendCapabilityUnverified, assessment.State);
    }

    [Fact]
    public void MissingProjectorFile_IsReportedAsMissing()
    {
        var evaluator = FakeEvaluator(
            new Dictionary<string, GGUFModelMetadata?> { ["/models/vl.gguf"] = Metadata("/models/vl.gguf", "qwen2vl") },
            new HashSet<string>(StringComparer.Ordinal));

        var assessment = evaluator.Assess("/models/vl.gguf", "/opt/llama.cpp/llama-server", "/models/absent-mmproj.gguf");

        Assert.Equal(ProjectorCompatibility.Missing, assessment.ProjectorCompatibility);
        Assert.False(assessment.IsVisionToggleEnabled);
    }

    [Fact]
    public void IncompatibleProjector_PositiveEvidenceFromIdentityMetadata()
    {
        // Both files declare identity metadata but for different models: the
        // projector belongs to Qwen4, the selected model is Qwen_Qwen3.5.
        var existing = new HashSet<string>(StringComparer.Ordinal) { "/models/mmproj.gguf" };
        var evaluator = FakeEvaluator(
            new Dictionary<string, GGUFModelMetadata?>
            {
                ["/models/vl.gguf"] = Metadata("/models/vl.gguf", "qwen35", type: "model", basename: "Qwen_Qwen3.5"),
                ["/models/mmproj.gguf"] = Metadata("/models/mmproj.gguf", "clip", type: "mmproj", basename: "Qwen4", hasVisionEncoder: true),
            },
            existing);

        var assessment = evaluator.Assess("/models/vl.gguf", "/opt/llama.cpp/llama-server", "/models/mmproj.gguf");

        Assert.Equal(ProjectorCompatibility.Incompatible, assessment.ProjectorCompatibility);
        Assert.NotNull(assessment.CompatibilityEvidence);
        Assert.False(assessment.IsVisionToggleEnabled);
    }

    [Fact]
    public void UnknownCapabilityModel_WithNameMatchingProjector_IsPromotedToVisionCapable()
    {
        // No metadata on either side: only the file-name identity links them.
        var existing = new HashSet<string>(StringComparer.Ordinal)
        {
            "/models/mmproj-Qwen4-35B-A3B-BF16.gguf",
        };
        var evaluator = FakeEvaluator(new Dictionary<string, GGUFModelMetadata?>(), existing);

        var assessment = evaluator.Assess(
            "/models/Qwen4-35B-A3B-Q4_K_M.gguf",
            "/opt/llama.cpp/llama-server",
            "/models/mmproj-Qwen4-35B-A3B-BF16.gguf");

        Assert.Equal(ModelVisionCapability.VisionCapable, assessment.ModelCapability);
        Assert.Equal(ProjectorCompatibility.Compatible, assessment.ProjectorCompatibility);
        Assert.True(assessment.IsVisionToggleEnabled);
    }

    [Fact]
    public void ProjectorNameNotMatchingModelIdentity_StaysUnverified()
    {
        var existing = new HashSet<string>(StringComparer.Ordinal) { "/models/mmproj-SomeOtherModel.gguf" };
        var evaluator = FakeEvaluator(new Dictionary<string, GGUFModelMetadata?>(), existing);

        var compatibility = evaluator.AssessProjectorCompatibility("/models/Qwen4-35B-A3B-Q4_K_M.gguf", "/models/mmproj-SomeOtherModel.gguf");

        Assert.Equal(ProjectorCompatibility.Unverified, compatibility);
    }

    // ---------------------------------------------------------------
    // GGUF metadata reader (real files)
    // ---------------------------------------------------------------

    [Fact]
    public void GgufMetadataReader_ReadsIdentityAndVisionKeysFromRealFile()
    {
        // Mirrors the real AIGEN10 fixtures: main model qwen35 with basename,
        // projector declaring clip/mmproj identity metadata.
        var modelPath = WriteSyntheticGguf(
            "qwen35-model.gguf", "qwen35",
            type: "model", basename: "Qwen_Qwen3.5");
        var projectorPath = WriteSyntheticGguf(
            "mmproj-qwen35.gguf", "clip",
            type: "mmproj", basename: "Qwen_Qwen3.5",
            hasVisionEncoder: true, projectorType: "qwen3vl_merger",
            projectionDimension: 4096);

        var model = GGUFMetadataReader.TryRead(modelPath);
        var projector = GGUFMetadataReader.TryRead(projectorPath);

        Assert.NotNull(model);
        Assert.Equal("qwen35", model!.Architecture);
        Assert.Equal("model", model.Type);
        Assert.Equal("Qwen_Qwen3.5", model.Basename);
        Assert.False(model.HasVisionIndicators);

        Assert.NotNull(projector);
        Assert.Equal("clip", projector!.Architecture);
        Assert.Equal("mmproj", projector.Type);
        Assert.Equal("Qwen_Qwen3.5", projector.Basename);
        Assert.True(projector.HasVisionEncoder);
        Assert.Equal("qwen3vl_merger", projector.ProjectorType);
        Assert.Equal(4096, projector.ProjectionDimension);
        Assert.True(projector.HasVisionIndicators);
    }

    [Fact]
    public void GgufMetadataReader_RejectsNonGgufAndMissingFiles()
    {
        var garbage = FilePath("garbage.gguf");
        File.WriteAllBytes(garbage, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);

        Assert.Null(GGUFMetadataReader.TryRead(garbage));
        Assert.Null(GGUFMetadataReader.TryRead(FilePath("does-not-exist.gguf")));
    }

    // ---------------------------------------------------------------
    // Projector discovery (real files)
    // ---------------------------------------------------------------

    [Fact]
    public void ProjectorDiscovery_FindsProjectorFiles_ExcludesDisabledAndNonGguf()
    {
        var models = FilePath("models");
        Directory.CreateDirectory(models);
        File.WriteAllBytes(Path.Combine(models, "mmproj-Qwen4.gguf"), Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(models, "mmproj-Qwen4.gguf.disabled"), Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(models, "Qwen4-35B-A3B-Q4_K_M.gguf"), Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(models, "notes.txt"), Array.Empty<byte>());

        var discovered = new MultimodalProjectorDiscovery().Discover([models]);

        var discoveredFiles = discovered.Select(entry => entry.FilePath).ToList();
        Assert.Contains(discoveredFiles, file => file.EndsWith("mmproj-Qwen4.gguf", StringComparison.Ordinal));
        Assert.DoesNotContain(discoveredFiles, file => file.EndsWith(".disabled", StringComparison.Ordinal));
        Assert.All(discovered, entry => Assert.Contains("mmproj", Path.GetFileName(entry.FilePath), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ProjectorDiscovery_SkipsMissingDirectories()
    {
        var discovered = new MultimodalProjectorDiscovery().Discover([FilePath("absent")]);

        Assert.Empty(discovered);
    }

    [Fact]
    public void ProjectorDiscovery_IncludeDisabled_IncludesDisabledProjectorFiles()
    {
        var models = FilePath("models");
        Directory.CreateDirectory(models);
        File.WriteAllBytes(Path.Combine(models, "mmproj-Qwen4.gguf"), Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(models, "mmproj-Qwen4.gguf.disabled"), Array.Empty<byte>());

        Assert.DoesNotContain(
            new MultimodalProjectorDiscovery().Discover([models]),
            entry => entry.FilePath.EndsWith(".gguf.disabled", StringComparison.Ordinal));

        var withDisabled = new MultimodalProjectorDiscovery().Discover([models], includeDisabled: true);
        Assert.Contains(withDisabled, entry => entry.FilePath.EndsWith(".gguf.disabled", StringComparison.Ordinal));
        Assert.Contains(withDisabled, entry => entry.FilePath.EndsWith("mmproj-Qwen4.gguf", StringComparison.Ordinal));
    }

    // ---------------------------------------------------------------
    // Real AIGEN10 metadata fixtures: capability via associated projector
    // ---------------------------------------------------------------

    private string WriteQwen35Model() =>
        WriteSyntheticGguf("Qwen_Qwen3.5-9B.gguf", "qwen35", type: "model", basename: "Qwen_Qwen3.5");

    private string WriteQwen35Projector(bool disabled) =>
        WriteSyntheticGguf(
            disabled ? "mmproj-Qwen_Qwen3.5.gguf.disabled" : "mmproj-Qwen_Qwen3.5.gguf",
            "clip",
            type: "mmproj",
            basename: "Qwen_Qwen3.5",
            hasVisionEncoder: true,
            projectorType: "qwen3vl_merger",
            projectionDimension: disabled ? 5120UL : 4096UL);

    [Fact]
    public void Qwen35Model_UnknownArchitecture_DetectedVisionCapableViaAssociatedProjector()
    {
        // The qwen35 main model carries no vision metadata of its own; the
        // capability must be established by the associated projector evidence,
        // including a projector disabled with the .gguf.disabled suffix.
        var modelPath = WriteQwen35Model();
        var disabledProjector = WriteQwen35Projector(disabled: true);

        var assessment = new VisionCapabilityEvaluator().Assess(
            modelPath,
            "/opt/llama.cpp/llama-server",
            projectorPath: null,
            associatedProjectorPaths: [disabledProjector]);

        Assert.Equal(ModelVisionCapability.VisionCapable, assessment.ModelCapability);
        // The disabled projector is evidence only: it is never auto-selected,
        // so a usable projector is still required.
        Assert.Equal(ProjectorCompatibility.NotSelected, assessment.ProjectorCompatibility);
        Assert.Equal(VisionCapabilityState.ProjectorRequired, assessment.State);
        Assert.False(assessment.IsVisionToggleEnabled);
    }

    [Fact]
    public void Qwen4ExpModel_CapabilityNotAssumedTextOnly_ArchitectureIsNeverPrefixMatched()
    {
        // qwen4exp shares its "qwen" family prefix with the confirmed
        // text-only qwen2 architecture family; broad prefix matching would
        // wrongly classify it. Only the associated projector establishes it.
        var modelPath = WriteSyntheticGguf("Qwen4.gguf", "qwen4exp", type: "model", basename: "Qwen4");
        var disabledProjector = WriteSyntheticGguf(
            "mmproj-Qwen4.gguf.disabled", "clip",
            type: "mmproj", basename: "Qwen4",
            hasVisionEncoder: true, projectorType: "qwen3vl_merger",
            projectionDimension: 2048);

        var assessment = new VisionCapabilityEvaluator().Assess(
            modelPath,
            "/opt/llama.cpp/llama-server",
            projectorPath: null,
            associatedProjectorPaths: [disabledProjector]);

        Assert.Equal(ModelVisionCapability.VisionCapable, assessment.ModelCapability);
        Assert.Equal(VisionCapabilityState.ProjectorRequired, assessment.State);
    }

    [Fact]
    public void CrossModelProjector_IsRejectedByIdentity_AndIsNotCapabilityEvidence()
    {
        // All real projectors share architecture "clip"; only identity
        // metadata distinguishes them. A Qwen4 projector must not validate a
        // Qwen3.5 model, nor promote its capability.
        var modelPath = WriteSyntheticGguf("Qwen_Qwen3.5-9B.gguf", "qwen35", type: "model", basename: "Qwen_Qwen3.5");
        var crossModelProjector = WriteSyntheticGguf(
            "mmproj-Qwen4.gguf", "clip",
            type: "mmproj", basename: "Qwen4",
            hasVisionEncoder: true, projectorType: "qwen3vl_merger",
            projectionDimension: 2048);

        var evaluator = new VisionCapabilityEvaluator();

        var assessment = evaluator.Assess(
            modelPath,
            "/opt/llama.cpp/llama-server",
            projectorPath: crossModelProjector,
            associatedProjectorPaths: [crossModelProjector]);

        Assert.Equal(ProjectorCompatibility.Incompatible, assessment.ProjectorCompatibility);
        Assert.False(assessment.IsVisionToggleEnabled);

        // Capability evidence from the associated projector must require an
        // identity match; a different identity stays unverified, never text-only.
        var assessmentWithoutProjector = evaluator.Assess(
            modelPath,
            "/opt/llama.cpp/llama-server",
            projectorPath: null,
            associatedProjectorPaths: [crossModelProjector]);

        Assert.Equal(ModelVisionCapability.Unknown, assessmentWithoutProjector.ModelCapability);
        Assert.Equal(VisionCapabilityState.CapabilityNotVerified, assessmentWithoutProjector.State);
    }

    [Fact]
    public void Qwen25CoderFixture_IsConfirmedTextOnly_NotApplicable()
    {
        // The real Qwen2.5-Coder-3B fixture: architecture qwen2, no vision
        // metadata. Exact-match architecture classification only — the model
        // must stay confirmed text-only and projectors not applicable.
        var modelPath = WriteSyntheticGguf(
            "Qwen2.5-Coder-3B.gguf", "qwen2", type: "model", basename: "Qwen2.5-Coder");
        var projectorPath = WriteQwen35Projector(disabled: false);

        var assessment = new VisionCapabilityEvaluator().Assess(
            modelPath,
            "/opt/llama.cpp/llama-server",
            projectorPath);

        Assert.Equal(ModelVisionCapability.TextOnlyConfirmed, assessment.ModelCapability);
        Assert.Equal(VisionCapabilityState.NotApplicable, assessment.State);
        Assert.Equal(ProjectorCompatibility.NotApplicable, assessment.ProjectorCompatibility);
        Assert.False(assessment.IsVisionToggleEnabled);
    }

    // ---------------------------------------------------------------
    // Launch argument construction
    // ---------------------------------------------------------------

    private static InferenceServerSettings BaselineSettings() => new()
    {
        LlamaServerPath = "/opt/llama.cpp/llama-server",
        BackendLibraryDirectories = [],
        SelectedModelPath = "/mnt/ai/Models/Qwen4-35B-A3B-Q4_K_M.gguf",
        ApiHost = "192.168.1.149",
        ApiPort = 1234,
        ContextSize = 4096,
        ParallelSlots = 1,
        GpuDevices = [],
        SplitMode = null,
        AutoFit = false,
        FlashAttention = false,
        KvUnified = false,
        KvUnifiedPerSlotContext = null,
        ApiKey = "super-secret-key",
    };

    [Fact]
    public void VisionEnabled_AddsMmprojArgumentAndPreservesRedaction()
    {
        var settings = BaselineSettings();
        settings.EnableVision = true;
        settings.SelectedProjectorPath = "/mnt/ai/Models/mmproj-Qwen4.gguf";

        var arguments = LaunchCommandBuilder.BuildArguments(settings);
        var list = arguments.ToList();
        var index = list.IndexOf("--mmproj");
        Assert.True(index >= 0, "Vision-enabled launch must pass --mmproj.");
        Assert.Equal("/mnt/ai/Models/mmproj-Qwen4.gguf", list[index + 1]);

        // Credential handling is unchanged: preview redacts, process gets the key.
        var preview = LaunchCommandBuilder.BuildPreview(settings);
        Assert.Contains("********", preview);
        Assert.DoesNotContain("super-secret-key", preview);

        var apiKeyIndex = list.IndexOf("--api-key");
        Assert.True(apiKeyIndex >= 0);
        Assert.Equal("super-secret-key", list[apiKeyIndex + 1]);
    }

    [Fact]
    public void VisionDisabled_WithLlamaFamilyBackend_AlwaysAddsNoMmproj()
    {
        // The installed backend was verified via --help to support --no-mmproj:
        // vision-disabled launches must explicitly suppress automatic projector
        // discovery even when no adjacent projector file exists, so inherited
        // environment settings cannot unintentionally enable projector loading.
        var settings = BaselineSettings();
        settings.EnableVision = false;
        settings.SelectedProjectorPath = null;

        var arguments = LaunchCommandBuilder.BuildArguments(settings);
        var list = arguments.ToList();

        Assert.Contains("--no-mmproj", list);
        Assert.DoesNotContain("--mmproj", list);
        // Exactly one projector-related argument is ever supplied.
        Assert.Single(list, argument => argument.StartsWith("--", StringComparison.Ordinal) && argument.Contains("mmproj", StringComparison.Ordinal));
    }

    [Fact]
    public void VisionDisabled_WithUnsupportedBackend_AddsNoProjectorArguments()
    {
        // Non-llama.cpp backends are not assumed to accept projector arguments.
        var settings = BaselineSettings();
        settings.LlamaServerPath = "/opt/exotic-backend";
        settings.EnableVision = false;
        settings.SelectedProjectorPath = null;

        var list = LaunchCommandBuilder.BuildArguments(settings).ToList();

        Assert.DoesNotContain("--no-mmproj", list);
        Assert.DoesNotContain("--mmproj", list);
    }

    [Fact]
    public void VisionDisabled_WithAdjacentProjectorFile_AddsNoMmprojFlag()
    {
        var models = FilePath("models");
        Directory.CreateDirectory(models);
        var modelPath = Path.Combine(models, "Qwen4-35B-A3B-Q4_K_M.gguf");
        File.WriteAllBytes(modelPath, Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(models, "mmproj-Qwen4.gguf"), Array.Empty<byte>());

        var settings = BaselineSettings();
        settings.SelectedModelPath = modelPath;
        settings.EnableVision = false;
        settings.SelectedProjectorPath = null;

        var list = LaunchCommandBuilder.BuildArguments(settings).ToList();

        // Automatic projector discovery must be explicitly suppressed.
        Assert.Contains("--no-mmproj", list);
        // The value-less flag must not swallow the next argument as its value.
        Assert.DoesNotContain("--mmproj", list);
    }

    // ---------------------------------------------------------------
    // Pre-launch validation
    // ---------------------------------------------------------------

    [Fact]
    public void VisionEnabled_WithoutProjectorSelection_BlocksLaunchWithActionableIssue()
    {
        var validator = new PreLaunchValidator(fileExists: _ => true, checkPortAvailability: false);
        var settings = BaselineSettings();
        settings.EnableVision = true;
        settings.SelectedProjectorPath = null;

        var result = validator.Validate(settings);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Contains("projector", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void VisionEnabled_WithIncompatibleProjector_BlocksLaunch()
    {
        // Cross-model projector: real metadata shows identical projector
        // architectures are not compatibility evidence; identity metadata is.
        var modelPath = WriteSyntheticGguf("vl-model.gguf", "qwen35", type: "model", basename: "Qwen_Qwen3.5");
        var projectorPath = WriteSyntheticGguf("mmproj-other.gguf", "clip", type: "mmproj", basename: "Qwen4", hasVisionEncoder: true);

        var validator = new PreLaunchValidator(fileExists: File.Exists, checkPortAvailability: false);
        var settings = BaselineSettings();
        settings.SelectedModelPath = modelPath;
        settings.LlamaServerPath = "/opt/llama.cpp/llama-server";
        settings.EnableVision = true;
        settings.SelectedProjectorPath = projectorPath;

        var result = validator.Validate(settings);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Contains("incompatible", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void VisionEnabled_WithUnverifiedCompatibility_BlocksLaunch()
    {
        // Uncertain projector compatibility must never silently enable vision:
        // the pre-launch validation blocks until compatibility is established.
        var validator = new PreLaunchValidator(fileExists: _ => true, checkPortAvailability: false);
        var settings = BaselineSettings();
        settings.EnableVision = true;
        settings.SelectedProjectorPath = "/mnt/ai/Models/mmproj-unknown.gguf";

        var result = validator.Validate(settings);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Contains("compatibility", StringComparison.OrdinalIgnoreCase));
    }

    // ---------------------------------------------------------------
    // Settings persistence and backward compatibility
    // ---------------------------------------------------------------

    [Fact]
    public void VisionSettingsRoundTripThroughSettingsStore()
    {
        var store = new SettingsStore(_directory);
        var settings = new InferenceServerSettings
        {
            SelectedModelPath = "/mnt/ai/Models/model.gguf",
            EnableVision = true,
            SelectedProjectorPath = "/mnt/ai/Models/mmproj-model.gguf",
        };

        store.Save(settings);
        var loaded = new SettingsStore(_directory).Load();

        Assert.True(loaded.EnableVision);
        Assert.Equal("/mnt/ai/Models/mmproj-model.gguf", loaded.SelectedProjectorPath);
    }

    [Fact]
    public void LegacySettingsFileWithoutVisionFields_LoadsWithSafeDefaults()
    {
        Directory.CreateDirectory(_directory);
        var legacyJson = """
        {
          "LlamaServerPath": "/opt/llama.cpp/llama-server",
          "SelectedModelPath": "/mnt/ai/Models/model.gguf",
          "ApiHost": "192.168.1.149",
          "ApiPort": 1234,
          "ContextSize": 4096,
          "ParallelSlots": 1,
          "ApiKey": "legacy-secret"
        }
        """;
        File.WriteAllText(Path.Combine(_directory, "settings.json"), legacyJson);

        var loaded = new SettingsStore(_directory).Load();

        Assert.False(loaded.EnableVision, "Legacy configurations must default vision off.");
        Assert.Null(loaded.SelectedProjectorPath);
        Assert.Equal("/opt/llama.cpp/llama-server", loaded.LlamaServerPath);
        Assert.Equal("legacy-secret", loaded.ApiKey);
    }

    // ---------------------------------------------------------------
    // View-model behaviour and lifecycle safety
    // ---------------------------------------------------------------

    private AppServices CreateServices() => new(new SettingsStore(_directory));

    [Fact]
    public void TextOnlyModel_HidesProjectorSettingsAndDisablesToggle()
    {
        var modelPath = WriteSyntheticGguf("text-model.gguf", "qwen2");
        var services = CreateServices();
        services.Settings.SelectedModelPath = modelPath;
        services.Settings.LlamaServerPath = "/opt/llama.cpp/llama-server";

        var configuration = new ConfigurationViewModel(services);

        Assert.False(configuration.IsVisionToggleEnabled);
        Assert.False(configuration.AreProjectorSettingsVisible);
        Assert.Contains("text-only", configuration.VisionStatusText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void VisionCapableModel_ToggleEditable_EnablesMmprojArgumentAndPersistsPreference()
    {
        var modelPath = WriteSyntheticGguf("vl-model.gguf", "qwen2vl");
        var projectorPath = WriteSyntheticGguf("mmproj-vl.gguf", "clip", type: "mmproj", hasVisionEncoder: true);

        var services = CreateServices();
        services.Settings.SelectedModelPath = modelPath;
        services.Settings.LlamaServerPath = "/opt/llama.cpp/llama-server";

        var configuration = new ConfigurationViewModel(services);

        // Without a projector the toggle stays disabled; selecting a compatible
        // projector makes it editable — and never enables vision automatically.
        Assert.False(configuration.IsVisionToggleEnabled);
        Assert.False(configuration.EnableVision);

        configuration.ProjectorPathText = projectorPath;

        Assert.True(configuration.IsVisionToggleEnabled);
        Assert.False(configuration.EnableVision, "Selecting a projector must not enable vision automatically.");

        configuration.EnableVision = true;

        Assert.True(services.Settings.EnableVision);
        Assert.True(configuration.IsVisionToggleEnabled);
        Assert.Contains("--mmproj", configuration.LaunchCommandPreview);
    }

    [Fact]
    public void UnknownCapabilityModel_ToggleDisabled_StatusStatesCapabilityNotVerified()
    {
        var garbage = FilePath("unknown-model.gguf");
        File.WriteAllBytes(garbage, [0, 1, 2, 3]);

        var services = CreateServices();
        services.Settings.SelectedModelPath = garbage;
        services.Settings.LlamaServerPath = "/opt/llama.cpp/llama-server";

        var configuration = new ConfigurationViewModel(services);

        Assert.False(configuration.IsVisionToggleEnabled);
        Assert.Contains("not verified", configuration.VisionStatusText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("next manual start or restart", configuration.RestartNoticeText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ModelSelectionChange_RevalidatesProjectorCompatibility()
    {
        var visionModel = WriteSyntheticGguf("vl-model.gguf", "qwen2vl");
        var textModel = WriteSyntheticGguf("text-model.gguf", "qwen2");
        var projectorPath = WriteSyntheticGguf("mmproj-vl.gguf", "clip", type: "mmproj", hasVisionEncoder: true);

        var services = CreateServices();
        services.Settings.SelectedModelPath = visionModel;
        services.Settings.LlamaServerPath = "/opt/llama.cpp/llama-server";

        var configuration = new ConfigurationViewModel(services);
        configuration.ProjectorPathText = projectorPath;
        Assert.True(configuration.IsVisionToggleEnabled);

        // Switching to a confirmed text-only model must invalidate the previous
        // vision state rather than silently reuse the projector.
        services.Settings.SelectedModelPath = textModel;

        Assert.False(configuration.IsVisionToggleEnabled);
        Assert.False(configuration.EnableVision);
        Assert.False(configuration.AreProjectorSettingsVisible);
    }

    [Fact]
    public async Task VisionSettingChange_NeverStartsOrRestartsInference()
    {
        var runner = new SimulatedProcessRunner();
        var probe = new ManualReadinessProbe { IsReady = true };
        var settings = BaselineSettings();
        using var controller = new InferenceServerController(
            settings,
            runner,
            probe,
            externalScanner: NoExternalProcessScanner.Instance,
            checkPortAvailability: false,
            fileExists: path => true,
            readinessTimeout: TimeSpan.FromSeconds(5),
            readinessPollInterval: TimeSpan.FromMilliseconds(5),
            stopGracePeriod: TimeSpan.FromMilliseconds(50));

        await controller.StartAsync();
        Assert.Equal(ServerState.Running, controller.State);
        var launchedAfterStart = runner.LaunchedProcesses.Count;

        // Vision preference changes must not touch the process lifecycle.
        settings.EnableVision = true;
        settings.SelectedProjectorPath = "/mnt/ai/Models/mmproj.gguf";

        Assert.Equal(ServerState.Running, controller.State);
        Assert.Equal(launchedAfterStart, runner.LaunchedProcesses.Count);
    }

    [Fact]
    public void DiscoverProjectorsCommand_SelectsCompatibleCandidate_NeverEnablesVision()
    {
        var models = FilePath("models");
        Directory.CreateDirectory(models);
        var modelPath = Path.Combine(models, "Qwen4-35B-A3B-Q4_K_M.gguf");
        File.WriteAllBytes(modelPath, Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(models, "mmproj-Qwen4-35B-A3B-BF16.gguf"), Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(models, "mmproj-Unrelated.gguf.disabled"), Array.Empty<byte>());

        var services = CreateServices();
        services.Settings.SelectedModelPath = modelPath;
        services.Settings.LlamaServerPath = "/opt/llama.cpp/llama-server";
        services.Settings.ModelSearchDirectories = [models];

        var configuration = new ConfigurationViewModel(services);
        configuration.DiscoverProjectorsCommand.Execute(null);

        // The compatible projector is selected, the .disabled file is never
        // restored, and vision is not enabled automatically.
        Assert.Equal(Path.Combine(models, "mmproj-Qwen4-35B-A3B-BF16.gguf"), services.Settings.SelectedProjectorPath);
        Assert.False(services.Settings.EnableVision);
        Assert.True(configuration.IsVisionToggleEnabled);
    }

    [Fact]
    public void VisionCapabilityIsReEvaluatedWhenModelSelectionChangesOnModelsPage()
    {
        var services = CreateServices();
        services.Settings.LlamaServerPath = "/opt/llama.cpp/llama-server";
        var configuration = new ConfigurationViewModel(services);
        Assert.StartsWith("Capability not verified", configuration.VisionStatusText, StringComparison.Ordinal);

        // Real discovery of a synthetic vision-capable model on the Models page.
        var modelPath = WriteSyntheticGguf("vision-model.gguf", "qwen2vl");
        var models = new ModelsViewModel(services);
        models.SearchDirectoriesText = _directory;
        models.DiscoverModelsCommand.Execute(null);

        var discovered = Assert.Single(models.DiscoveredModels);
        Assert.Equal(modelPath, discovered.FilePath);
        models.SelectedModel = discovered;
        models.UseSelectedModelCommand.Execute(null);

        // The Configuration page re-evaluates immediately: the selected model's
        // metadata establishes vision capability without any restart.
        Assert.Equal(modelPath, services.Settings.SelectedModelPath);
        Assert.StartsWith("Vision capable", configuration.VisionStatusText, StringComparison.Ordinal);
        Assert.False(configuration.EnableVision);
    }

    [Fact]
    public void ProjectorDiscoveryUsesSearchDirectoriesEnteredOnModelsPage()
    {
        var services = CreateServices();
        services.Settings.LlamaServerPath = "/opt/llama.cpp/llama-server";
        var configuration = new ConfigurationViewModel(services);

        var modelsDirectory = FilePath("AI Models");
        Directory.CreateDirectory(modelsDirectory);
        WriteSyntheticGguf("Qwen4-35B-A3B-Q4_K_M.gguf", "qwen35", type: "model", basename: "Qwen4",
            directory: modelsDirectory);
        var projectorPath = WriteSyntheticGguf("mmproj-Qwen4-35B-A3B-BF16.gguf", "clip",
            type: "mmproj", basename: "Qwen4", hasVisionEncoder: true, directory: modelsDirectory);

        var models = new ModelsViewModel(services);
        models.SearchDirectoriesText = modelsDirectory;
        models.DiscoverModelsCommand.Execute(null);

        // The projector never appears in the selectable main-model inventory.
        var discovered = Assert.Single(models.DiscoveredModels);
        Assert.DoesNotContain("mmproj", discovered.FileName, StringComparison.OrdinalIgnoreCase);
        models.SelectedModel = discovered;
        models.UseSelectedModelCommand.Execute(null);

        configuration.DiscoverProjectorsCommand.Execute(null);
        Assert.Equal(projectorPath, services.Settings.SelectedProjectorPath);
    }
}

