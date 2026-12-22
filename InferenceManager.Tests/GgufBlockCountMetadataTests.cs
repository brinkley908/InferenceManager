using System.Text;
using InferenceManager.Core;

namespace InferenceManager.Tests;

/// <summary>
/// Regression coverage for the GGUF transformer block count captured by
/// <see cref="GGUFMetadataReader"/>. The block count is the exact
/// "&lt;architecture&gt;.block_count" metadata value of the declared
/// general.architecture: valid positive, non-overflowing, unambiguous values
/// are captured; everything else stays unavailable (null) and is never
/// invented.
/// </summary>
public sealed class GgufBlockCountMetadataTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "InferenceManagerGgufBlock-" + Guid.NewGuid().ToString("N"));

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

    private static void WriteUInt64(BinaryWriter writer, ulong value)
    {
        writer.Write((uint)(value & 0xFFFFFFFFUL));
        writer.Write((uint)(value >> 32));
    }

    private static void WriteStringPayload(BinaryWriter writer, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        WriteUInt64(writer, (ulong)bytes.Length);
        writer.Write(bytes);
    }

    /// <summary>
    /// Writes a structurally valid synthetic GGUF v3 file whose key-value
    /// metadata section carries exactly the supplied entries, in order.
    /// </summary>
    private string WriteGguf(string name, params (string Key, uint Type, Action<BinaryWriter> Payload)[] entries)
    {
        var path = FilePath(name);
        Directory.CreateDirectory(_directory);

        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);

        writer.Write(0x46554747u); // magic "GGUF"
        writer.Write(3u);          // format version
        WriteUInt64(writer, 0);    // tensor count (unused by the reader)
        WriteUInt64(writer, (ulong)entries.Length);

        foreach (var (key, type, payload) in entries)
        {
            var keyBytes = Encoding.UTF8.GetBytes(key);
            WriteUInt64(writer, (ulong)keyBytes.Length);
            writer.Write(keyBytes);
            writer.Write(type);
            payload(writer);
        }

        return path;
    }

    private static (string, uint, Action<BinaryWriter>) StringEntry(string key, string value) =>
        (key, 8, writer => WriteStringPayload(writer, value));

    private static (string, uint, Action<BinaryWriter>) UInt32Entry(string key, uint value) =>
        (key, 4, writer => writer.Write(value));

    // ---- Valid block counts ----

    [Fact]
    public void ValidBlockCountAfterArchitectureIsCaptured()
    {
        var path = WriteGguf(
            "after.gguf",
            StringEntry("general.name", "synthetic"),
            StringEntry("general.architecture", "llama"),
            UInt32Entry("llama.block_count", 32));

        var metadata = GGUFMetadataReader.TryRead(path);

        Assert.NotNull(metadata);
        Assert.Equal(32, metadata!.BlockCount);
        Assert.Equal("llama", metadata.Architecture);
    }

    [Fact]
    public void ValidBlockCountBeforeArchitectureIsCaptured()
    {
        var path = WriteGguf(
            "before.gguf",
            StringEntry("general.name", "synthetic"),
            UInt32Entry("llama.block_count", 32),
            StringEntry("general.architecture", "llama"));

        var metadata = GGUFMetadataReader.TryRead(path);

        Assert.NotNull(metadata);
        Assert.Equal(32, metadata!.BlockCount);
    }

    [Theory]
    [InlineData(0)] // u8
    [InlineData(1)] // i8
    [InlineData(2)] // u16
    [InlineData(3)] // i16
    [InlineData(4)] // u32
    [InlineData(5)] // i32
    [InlineData(10)] // u64
    [InlineData(11)] // i64
    public void EveryIntegerRepresentationIsSupported(uint type)
    {
        var path = WriteGguf(
            "typed-" + type + ".gguf",
            StringEntry("general.architecture", "qwen3"),
            ("qwen3.block_count", type, writer =>
            {
                switch (type)
                {
                    case 0: writer.Write((byte)18); break;
                    case 1: writer.Write((sbyte)18); break;
                    case 2: writer.Write((ushort)18); break;
                    case 3: writer.Write((short)18); break;
                    case 4: writer.Write((uint)18); break;
                    case 5: writer.Write((int)18); break;
                    case 10: WriteUInt64(writer, 18UL); break;
                    default: writer.Write((long)18); break;
                }
            }));

        var metadata = GGUFMetadataReader.TryRead(path);

        Assert.NotNull(metadata);
        Assert.Equal(18, metadata!.BlockCount);
    }

    // ---- Architecture matching ----

    [Fact]
    public void OnlyTheDeclaredArchitecturesBlockCountIsUsed()
    {
        var path = WriteGguf(
            "multi.gguf",
            StringEntry("general.architecture", "llama"),
            UInt32Entry("llama.block_count", 32),
            UInt32Entry("qwen3.block_count", 99),
            UInt32Entry("other.block_count", 7));

        var metadata = GGUFMetadataReader.TryRead(path);

        Assert.NotNull(metadata);
        Assert.Equal(32, metadata!.BlockCount);
    }

    [Fact]
    public void UnrelatedVisionAndProjectorBlockCountsAreNeverUsed()
    {
        // The vision encoder's own block-count keys must not satisfy the
        // text model's architecture.
        var path = WriteGguf(
            "vision-keys.gguf",
            StringEntry("general.architecture", "llama"),
            StringEntry("general.type", "model"),
            UInt32Entry("clip.block_count", 24),
            UInt32Entry("vision.block_count", 12),
            UInt32Entry("mmproj.block_count", 5),
            ("clip.has_vision_encoder", 7u, writer => writer.Write(true)));

        var metadata = GGUFMetadataReader.TryRead(path);

        Assert.NotNull(metadata);
        Assert.Equal("llama", metadata!.Architecture);
        Assert.Null(metadata.BlockCount);
        Assert.True(metadata.HasVisionEncoder == true);
    }

    [Fact]
    public void MissingArchitectureYieldsNoBlockCount()
    {
        var path = WriteGguf(
            "no-arch.gguf",
            StringEntry("general.name", "synthetic"),
            UInt32Entry("llama.block_count", 32));

        var metadata = GGUFMetadataReader.TryRead(path);

        Assert.NotNull(metadata);
        Assert.Null(metadata!.Architecture);
        Assert.Null(metadata.BlockCount);
    }

    [Fact]
    public void EmptyArchitectureYieldsNoBlockCount()
    {
        var path = WriteGguf(
            "empty-arch.gguf",
            StringEntry("general.architecture", ""),
            UInt32Entry(".block_count", 32));

        var metadata = GGUFMetadataReader.TryRead(path);

        Assert.NotNull(metadata);
        Assert.Equal(string.Empty, metadata!.Architecture);
        Assert.Null(metadata.BlockCount);
    }

    [Fact]
    public void MissingBlockCountYieldsNull()
    {
        var path = WriteGguf(
            "no-blocks.gguf",
            StringEntry("general.architecture", "llama"));

        var metadata = GGUFMetadataReader.TryRead(path);

        Assert.NotNull(metadata);
        Assert.Null(metadata!.BlockCount);
    }

    // ---- Invalid values ----

    [Fact]
    public void ZeroBlockCountIsUnavailable()
    {
        var path = WriteGguf(
            "zero.gguf",
            StringEntry("general.architecture", "llama"),
            UInt32Entry("llama.block_count", 0));

        Assert.Null(GGUFMetadataReader.TryRead(path)!.BlockCount);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-32)]
    public void NegativeBlockCountIsUnavailable(int value)
    {
        var path = WriteGguf(
            "negative-" + value + ".gguf",
            StringEntry("general.architecture", "llama"),
            ("llama.block_count", 5u, writer => writer.Write(value))); // i32

        Assert.Null(GGUFMetadataReader.TryRead(path)!.BlockCount);
    }

    [Fact]
    public void NegativeSignedRepresentationsAreUnavailable()
    {
        // i16 and i64 negative values must not wrap into acceptable ranges.
        var shortPath = WriteGguf(
            "neg-i16.gguf",
            StringEntry("general.architecture", "llama"),
            ("llama.block_count", 3u, writer => writer.Write((short)-8)));
        Assert.Null(GGUFMetadataReader.TryRead(shortPath)!.BlockCount);

        var longPath = WriteGguf(
            "neg-i64.gguf",
            StringEntry("general.architecture", "llama"),
            ("llama.block_count", 11u, writer => writer.Write((long)-8)));
        Assert.Null(GGUFMetadataReader.TryRead(longPath)!.BlockCount);

        // Signed byte values keep their sign and stay unavailable.
        var bytePath = WriteGguf(
            "neg-i8.gguf",
            StringEntry("general.architecture", "llama"),
            ("llama.block_count", 1u, writer => writer.Write((sbyte)-8)));
        Assert.Null(GGUFMetadataReader.TryRead(bytePath)!.BlockCount);
    }

    [Fact]
    public void OverflowingBlockCountIsUnavailable()
    {
        // u64 value beyond the signed 32-bit range.
        var u64Path = WriteGguf(
            "overflow-u64.gguf",
            StringEntry("general.architecture", "llama"),
            ("llama.block_count", 10u, writer => WriteUInt64(writer, (ulong)int.MaxValue + 1UL)));
        Assert.Null(GGUFMetadataReader.TryRead(u64Path)!.BlockCount);

        // u32 value beyond the signed 32-bit range.
        var u32Path = WriteGguf(
            "overflow-u32.gguf",
            StringEntry("general.architecture", "llama"),
            ("llama.block_count", 4u, writer => writer.Write(uint.MaxValue)));
        Assert.Null(GGUFMetadataReader.TryRead(u32Path)!.BlockCount);
    }

    [Fact]
    public void IntMaxValueBlockCountIsAccepted()
    {
        var path = WriteGguf(
            "max.gguf",
            StringEntry("general.architecture", "llama"),
            ("llama.block_count", 10u, writer => WriteUInt64(writer, (ulong)int.MaxValue)));

        Assert.Equal(int.MaxValue, GGUFMetadataReader.TryRead(path)!.BlockCount);
    }

    [Fact]
    public void NonIntegerBlockCountTypesAreUnavailable()
    {
        // String-typed and float-typed block counts are invalid representations.
        var stringPath = WriteGguf(
            "string-blocks.gguf",
            StringEntry("general.architecture", "llama"),
            StringEntry("llama.block_count", "32"));
        Assert.Null(GGUFMetadataReader.TryRead(stringPath)!.BlockCount);

        var floatPath = WriteGguf(
            "float-blocks.gguf",
            StringEntry("general.architecture", "llama"),
            ("llama.block_count", 6u, writer => writer.Write(32f)));
        Assert.Null(GGUFMetadataReader.TryRead(floatPath)!.BlockCount);
    }

    [Fact]
    public void ConflictingDuplicateBlockCountsAreAmbiguousAndUnavailable()
    {
        var path = WriteGguf(
            "conflict.gguf",
            StringEntry("general.architecture", "llama"),
            UInt32Entry("llama.block_count", 32),
            UInt32Entry("llama.block_count", 33));

        Assert.Null(GGUFMetadataReader.TryRead(path)!.BlockCount);
    }

    [Fact]
    public void IdenticalDuplicateBlockCountsAreAccepted()
    {
        var path = WriteGguf(
            "duplicates.gguf",
            StringEntry("general.architecture", "llama"),
            UInt32Entry("llama.block_count", 32),
            UInt32Entry("llama.block_count", 32));

        Assert.Equal(32, GGUFMetadataReader.TryRead(path)!.BlockCount);
    }

    [Fact]
    public void MixedTypeBlockCountDuplicatesAreAmbiguousInBothOrderings()
    {
        // A valid integer combined with an invalid value under the identical
        // key is ambiguous, regardless of which declaration comes first.
        var intFirst = WriteGguf(
            "mixed-int-first.gguf",
            StringEntry("general.architecture", "a"),
            UInt32Entry("a.block_count", 32),
            StringEntry("a.block_count", "bad"));
        Assert.Null(GGUFMetadataReader.TryRead(intFirst)!.BlockCount);

        var stringFirst = WriteGguf(
            "mixed-string-first.gguf",
            StringEntry("general.architecture", "a"),
            StringEntry("a.block_count", "bad"),
            UInt32Entry("a.block_count", 32));
        Assert.Null(GGUFMetadataReader.TryRead(stringFirst)!.BlockCount);
    }

    [Fact]
    public void UnrelatedInvalidBlockCountDoesNotInvalidateValidArchitecture()
    {
        // Invalid values under a different architecture's key must not
        // suppress the valid, exactly matching count.
        var path = WriteGguf(
            "unrelated-invalid.gguf",
            StringEntry("general.architecture", "a"),
            UInt32Entry("a.block_count", 32),
            StringEntry("b.block_count", "bad"),
            ("b.block_count", 6u, writer => writer.Write((float)1f)));

        Assert.Equal(32, GGUFMetadataReader.TryRead(path)!.BlockCount);
    }

    [Fact]
    public void ConflictingArchitectureDeclarationsYieldNoBlockCountInBothOrderings()
    {
        // Conflicting general.architecture declarations make the block count
        // ambiguous regardless of declaration order.
        var ab = WriteGguf(
            "arch-ab.gguf",
            StringEntry("general.architecture", "a"),
            StringEntry("general.architecture", "b"),
            StringEntry("general.name", "synthetic"),
            UInt32Entry("a.block_count", 32),
            UInt32Entry("b.block_count", 48));
        var metadataAb = GGUFMetadataReader.TryRead(ab);
        Assert.NotNull(metadataAb);
        Assert.Null(metadataAb!.BlockCount);
        Assert.Equal("synthetic", metadataAb.Name);

        var ba = WriteGguf(
            "arch-ba.gguf",
            StringEntry("general.architecture", "b"),
            StringEntry("general.architecture", "a"),
            StringEntry("general.name", "synthetic"),
            UInt32Entry("a.block_count", 32),
            UInt32Entry("b.block_count", 48));
        var metadataBa = GGUFMetadataReader.TryRead(ba);
        Assert.NotNull(metadataBa);
        Assert.Null(metadataBa!.BlockCount);
        Assert.Equal("synthetic", metadataBa.Name);
    }

    [Fact]
    public void IdenticalRepeatedArchitectureDeclarationsRemainValid()
    {
        var path = WriteGguf(
            "arch-repeat.gguf",
            StringEntry("general.architecture", "llama"),
            StringEntry("general.architecture", "llama"),
            UInt32Entry("llama.block_count", 32));

        Assert.Equal(32, GGUFMetadataReader.TryRead(path)!.BlockCount);
    }

    // ---- 9f.3b: original last-string architecture behaviour is preserved ----

    [Fact]
    public void LlamaFollowedByQwen2VlPreservesTheLastArchitectureAndVisionClassification()
    {
        // The original reader assigned every encountered declaration to the
        // Architecture property; the last declaration must win for existing
        // vision classification consumers.
        var path = WriteGguf(
            "llama-then-qwen2vl.gguf",
            StringEntry("general.architecture", "llama"),
            StringEntry("general.architecture", "qwen2vl"),
            UInt32Entry("llama.block_count", 32),
            UInt32Entry("qwen2vl.block_count", 36));

        var metadata = GGUFMetadataReader.TryRead(path);

        Assert.NotNull(metadata);
        Assert.Equal("qwen2vl", metadata!.Architecture);
        // Block-count ambiguity is tracked independently and stays null.
        Assert.Null(metadata.BlockCount);

        // Vision classification follows the retained architecture:
        // qwen2vl is a vision-language architecture.
        var assessment = new VisionCapabilityEvaluator().Assess(path, backendPath: null, projectorPath: null);
        Assert.Equal(ModelVisionCapability.VisionCapable, assessment.ModelCapability);
    }

    [Fact]
    public void Qwen2VlFollowedByLlamaPreservesTheLastArchitectureAndVisionClassification()
    {
        var path = WriteGguf(
            "qwen2vl-then-llama.gguf",
            StringEntry("general.architecture", "qwen2vl"),
            StringEntry("general.architecture", "llama"),
            UInt32Entry("llama.block_count", 32),
            UInt32Entry("qwen2vl.block_count", 36));

        var metadata = GGUFMetadataReader.TryRead(path);

        Assert.NotNull(metadata);
        Assert.Equal("llama", metadata!.Architecture);
        // Conflicting declarations make the block count ambiguous in
        // either ordering, independently of the retained architecture.
        Assert.Null(metadata.BlockCount);

        // The retained llama architecture is positively text-only.
        var assessment = new VisionCapabilityEvaluator().Assess(path, backendPath: null, projectorPath: null);
        Assert.Equal(ModelVisionCapability.TextOnlyConfirmed, assessment.ModelCapability);
    }

    [Fact]
    public void RepeatedDeclarationCannotClearAnExistingArchitectureAmbiguity()
    {
        // Once a conflict has been observed, subsequent declarations —
        // including a repeated return to the earlier value — cannot restore
        // a block count.
        var llamaSandwiched = WriteGguf(
            "llama-qwen2vl-llama.gguf",
            StringEntry("general.architecture", "llama"),
            StringEntry("general.architecture", "qwen2vl"),
            StringEntry("general.architecture", "llama"),
            UInt32Entry("llama.block_count", 32),
            UInt32Entry("qwen2vl.block_count", 36));

        var metadataLlamaSandwiched = GGUFMetadataReader.TryRead(llamaSandwiched);
        Assert.NotNull(metadataLlamaSandwiched);
        Assert.Equal("llama", metadataLlamaSandwiched!.Architecture);
        Assert.Null(metadataLlamaSandwiched.BlockCount);

        var qwen2vlSandwiched = WriteGguf(
            "qwen2vl-llama-qwen2vl.gguf",
            StringEntry("general.architecture", "qwen2vl"),
            StringEntry("general.architecture", "llama"),
            StringEntry("general.architecture", "qwen2vl"),
            UInt32Entry("llama.block_count", 32),
            UInt32Entry("qwen2vl.block_count", 36));

        var metadataQwen2vlSandwiched = GGUFMetadataReader.TryRead(qwen2vlSandwiched);
        Assert.NotNull(metadataQwen2vlSandwiched);
        Assert.Equal("qwen2vl", metadataQwen2vlSandwiched!.Architecture);
        Assert.Null(metadataQwen2vlSandwiched.BlockCount);
    }

    // ---- Existing protections and metadata preserved ----

    [Fact]
    public void TruncatedAndGarbageFilesStillReturnNull()
    {
        var complete = WriteGguf(
            "truncated-source.gguf",
            StringEntry("general.architecture", "llama"),
            UInt32Entry("llama.block_count", 32));

        var bytes = File.ReadAllBytes(complete);
        var truncated = FilePath("truncated.gguf");
        File.WriteAllBytes(truncated, bytes[..(bytes.Length - 4)]);
        Assert.Null(GGUFMetadataReader.TryRead(truncated));

        var garbage = FilePath("garbage.gguf");
        File.WriteAllBytes(garbage, [1, 2, 3, 4, 5, 6, 7, 8]);
        Assert.Null(GGUFMetadataReader.TryRead(garbage));
    }

    [Fact]
    public void InvalidBlockCountDoesNotEraseOtherMetadata()
    {
        var path = WriteGguf(
            "invalid-keeps-metadata.gguf",
            StringEntry("general.name", "synthetic"),
            StringEntry("general.architecture", "llama"),
            StringEntry("general.basename", "Model"),
            StringEntry("general.type", "model"),
            UInt32Entry("llama.block_count", 0));

        var metadata = GGUFMetadataReader.TryRead(path);

        Assert.NotNull(metadata);
        Assert.Null(metadata!.BlockCount);
        Assert.Equal("llama", metadata.Architecture);
        Assert.Equal("Model", metadata.Basename);
        Assert.Equal("model", metadata.Type);
        Assert.Equal("synthetic", metadata.Name);
    }

    [Fact]
    public void VisionEvidenceIsPreservedAlongsideBlockCount()
    {
        var path = WriteGguf(
            "vision.gguf",
            StringEntry("general.architecture", "qwen2vl"),
            StringEntry("general.type", "model"),
            ("clip.has_vision_encoder", 7u, writer => writer.Write(true)),
            StringEntry("clip.projector_type", "grok2v"),
            UInt32Entry("clip.vision.projection_dim", 1536),
            UInt32Entry("qwen2vl.block_count", 36));

        var metadata = GGUFMetadataReader.TryRead(path);

        Assert.NotNull(metadata);
        Assert.Equal(36, metadata!.BlockCount);
        Assert.True(metadata.HasVisionEncoder == true);
        Assert.Equal("grok2v", metadata.ProjectorType);
        Assert.Equal(1536, metadata.ProjectionDimension);
        Assert.True(metadata.HasVisionIndicators);
    }

    [Fact]
    public void ProjectorFileMetadataIsUnaffected()
    {
        // A projector (mmproj) file carries its own architecture; its block
        // count must never leak into a text model and vice versa.
        var projector = WriteGguf(
            "mmproj.gguf",
            StringEntry("general.architecture", "clip"),
            StringEntry("general.type", "mmproj"),
            ("clip.has_vision_encoder", 7u, writer => writer.Write(true)),
            StringEntry("clip.projector_type", "grok2v"),
            UInt32Entry("clip.vision.projection_dim", 1536));

        var metadata = GGUFMetadataReader.TryRead(projector);

        Assert.NotNull(metadata);
        Assert.Equal("mmproj", metadata!.Type);
        Assert.Equal("clip", metadata.Architecture);
        Assert.Null(metadata.BlockCount);
        Assert.True(metadata.HasVisionEncoder == true);
        Assert.Equal(1536, metadata.ProjectionDimension);
    }

    [Fact]
    public void ConfirmedProjectorWithBlockCountKeyIsSuppressedButIdentityIsPreserved()
    {
        // A confirmed multimodal projector (general.type = mmproj) must never
        // provide text-model offload guidance, even when its own architecture
        // declares a matching block count; all other evidence is preserved.
        var path = WriteGguf(
            "mmproj-with-blocks.gguf",
            StringEntry("general.architecture", "clip"),
            StringEntry("general.type", "mmproj"),
            ("clip.has_vision_encoder", 7u, writer => writer.Write(true)),
            StringEntry("clip.projector_type", "grok2v"),
            UInt32Entry("clip.vision.projection_dim", 1536),
            UInt32Entry("clip.block_count", 24));

        var metadata = GGUFMetadataReader.TryRead(path);

        Assert.NotNull(metadata);
        Assert.Null(metadata!.BlockCount);
        Assert.Equal("mmproj", metadata.Type);
        Assert.Equal("clip", metadata.Architecture);
        Assert.Equal("grok2v", metadata.ProjectorType);
        Assert.True(metadata.HasVisionEncoder == true);
        Assert.Equal(1536, metadata.ProjectionDimension);
        Assert.True(metadata.HasVisionIndicators);
    }

    [Fact]
    public void GenuineMultimodalLanguageModelKeepsBlockCount()
    {
        // A language model that merely carries vision metadata (its
        // general.type is not mmproj) must not be excluded.
        var path = WriteGguf(
            "multimodal-language.gguf",
            StringEntry("general.architecture", "qwen2vl"),
            StringEntry("general.type", "model"),
            ("clip.has_vision_encoder", 7u, writer => writer.Write(true)),
            StringEntry("clip.projector_type", "grok2v"),
            UInt32Entry("clip.vision.projection_dim", 1536),
            UInt32Entry("qwen2vl.block_count", 36));

        var metadata = GGUFMetadataReader.TryRead(path);

        Assert.NotNull(metadata);
        Assert.Equal(36, metadata!.BlockCount);
        Assert.Equal("model", metadata.Type);
        Assert.Equal("grok2v", metadata.ProjectorType);
    }

    // ---- Settings and launch behaviour are untouched ----

    [Fact]
    public void MetadataInspectionDoesNotModifySettingsOrLaunchArguments()
    {
        var path = WriteGguf(
            "inspect.gguf",
            StringEntry("general.architecture", "llama"),
            UInt32Entry("llama.block_count", 32));

        var settings = new InferenceServerSettings
        {
            SelectedModelPath = path,
            LlamaServerPath = "/opt/llama.cpp/llama-server",
        };

        var before = settings.Validate();
        var argumentsBefore = LaunchCommandBuilder.BuildArguments(settings);

        var metadata = GGUFMetadataReader.TryRead(path);

        Assert.NotNull(metadata);
        Assert.Equal(32, metadata!.BlockCount);
        Assert.Null(settings.GpuOffloadLayers);
        Assert.Null(settings.CpuThreads);
        Assert.Equal(before, settings.Validate());
        Assert.Equal(argumentsBefore, LaunchCommandBuilder.BuildArguments(settings));
    }
}