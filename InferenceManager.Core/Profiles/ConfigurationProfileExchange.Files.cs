using System.Text;

namespace InferenceManager.Core;

/// <summary>
/// The outcome of writing a portable profile document to a file: success,
/// the resolved absolute destination path (on success) and controlled
/// error messages that never echo imported or destination content.
/// </summary>
public sealed class ProfileExportFileResult
{
    internal ProfileExportFileResult(bool success, string? destinationPath, IReadOnlyList<string> errors)
    {
        Success = success;
        DestinationPath = destinationPath;
        Errors = errors;
    }

    /// <summary>True when the document was written and the destination now holds it.</summary>
    public bool Success { get; }

    /// <summary>The resolved absolute destination path; null when the export failed.</summary>
    public string? DestinationPath { get; }

    /// <summary>Controlled error messages; empty on success.</summary>
    public IReadOnlyList<string> Errors { get; }
}

/// <summary>
/// File-backed profile exchange: bounded, encoding-safe import reading and
/// destination-protected, atomic export writing on top of the pure
/// in-memory validation in <see cref="ConfigurationProfileExchange"/>.
/// </summary>
public static partial class ConfigurationProfileExchange
{
    /// <summary>
    /// The files an export must never replace: the live settings file, the
    /// profile storage file and their atomic-write temporary files, all in
    /// the per-user AIM application data directory. Compared case
    /// insensitively against the resolved absolute destination.
    /// </summary>
    private static readonly string[] ProtectedExportDestinations =
    [
        new SettingsStore().FilePath,
        new ConfigurationProfileStore().FilePath,
        new SettingsStore().FilePath + ".tmp",
        new ConfigurationProfileStore().FilePath + ".tmp",
    ];

    /// <summary>
    /// Reads a portable profile document from a file with a bounded read
    /// (the <see cref="MaximumDocumentBytes"/> UTF-8 byte limit is enforced
    /// while reading, not after), strict UTF-8 decoding with an optional
    /// UTF-8 byte-order mark, and controlled errors for missing,
    /// inaccessible, unreadable or malformed files. Imported content is
    /// never echoed in errors. The document then passes through exactly
    /// the same validation as <see cref="ImportProfile(string)"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    public static ProfileImportResult ImportProfileFromFile(string? path)
    {
        ArgumentNullException.ThrowIfNull(path);

        byte[] bytes;
        try
        {
            bytes = ReadBoundedFile(path);
        }
        catch (ControlledReadException e)
        {
            return ProfileImportResultFactory.Failure(e.Message);
        }

        // An optional UTF-8 byte-order mark is stripped before decoding;
        // its presence never becomes document content.
        var offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;

        string json;
        try
        {
            // Strict decoding: any invalid UTF-8 sequence is rejected rather
            // than silently replaced with U+FFFD.
            json = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
                .GetString(bytes, offset, bytes.Length - offset);
        }
        catch (DecoderFallbackException)
        {
            return ProfileImportResultFactory.Failure("The profile file is not valid UTF-8 text.");
        }

        return ImportProfile(json);
    }

    /// <summary>
    /// Writes one profile as a portable exchange document to a file. The
    /// document is produced by the credential-free
    /// <see cref="ExportProfile(ConfigurationProfile)"/> and must fit the
    /// <see cref="MaximumDocumentBytes"/> UTF-8 limit before anything is
    /// written; the destination must use the .json extension; protected AIM
    /// application-data files (plus any caller-supplied protected
    /// destinations) can never be replaced; and an existing destination is
    /// only replaced when <paramref name="overwriteExisting"/> is explicitly
    /// true. The write is atomic: a uniquely named temporary file in the
    /// destination directory is completed with a single move, so the
    /// destination's previous content is preserved on any failure and
    /// temporary files are cleaned up safely.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="profile"/> is null.</exception>
    public static ProfileExportFileResult ExportProfileToFile(
        ConfigurationProfile profile,
        string? destinationPath,
        bool overwriteExisting = false,
        IEnumerable<string>? additionalProtectedDestinations = null)
    {
        ArgumentNullException.ThrowIfNull(profile);

        if (string.IsNullOrWhiteSpace(destinationPath))
        {
            return ExportFailure("An export destination file is required.");
        }

        string resolved;
        try
        {
            resolved = Path.GetFullPath(destinationPath);
        }
        catch (ArgumentException)
        {
            return ExportFailure("The export destination path is not valid.");
        }

        if (!string.Equals(Path.GetExtension(resolved), ".json", StringComparison.OrdinalIgnoreCase))
        {
            return ExportFailure("The export destination must be a .json file.");
        }

        var protectedDestinations = ProtectedExportDestinations.ToList();
        if (additionalProtectedDestinations is not null)
        {
            foreach (var additional in additionalProtectedDestinations)
            {
                if (string.IsNullOrWhiteSpace(additional))
                {
                    continue;
                }

                try
                {
                    protectedDestinations.Add(Path.GetFullPath(additional));
                }
                catch (ArgumentException)
                {
                    // An invalid injected path simply cannot match anything.
                }
            }
        }

        if (protectedDestinations.Any(protectedPath =>
                string.Equals(resolved, protectedPath, StringComparison.OrdinalIgnoreCase)))
        {
            return ExportFailure("The export destination is a protected AIM application-data file and can never be written by an export.");
        }

        if (File.Exists(resolved) && !overwriteExisting)
        {
            return ExportFailure("A file already exists at the destination; explicit overwrite authorisation is required.");
        }

        string document;
        try
        {
            document = ExportProfile(profile);
        }
        catch (InvalidOperationException e)
        {
            return ExportFailure(e.Message);
        }

        // The document must satisfy the very same UTF-8 size limit that
        // import enforces, checked before any file is created or replaced,
        // so a successful export is always importable.
        var documentBytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(document);
        if (documentBytes.Length > MaximumDocumentBytes)
        {
            return ExportFailure($"Document exceeds the maximum supported size of {MaximumDocumentBytes} bytes.");
        }

        // Unique temporary name in the destination directory: the final move
        // is atomic, so the destination keeps its previous content unless
        // this call fully succeeds.
        var temporaryPath = resolved + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporaryPath, documentBytes);
            File.Move(temporaryPath, resolved, overwrite: overwriteExisting);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            TryDeleteTemporaryFile(temporaryPath);
            return ExportFailure("The export file could not be written; the destination was left unchanged.");
        }

        return new ProfileExportFileResult(true, resolved, []);
    }

    /// <summary>
    /// Reads at most <see cref="MaximumDocumentBytes"/> + 1 bytes from the
    /// file so an oversized document is rejected during the read without
    /// ever loading it fully into memory. All expected file-system failure
    /// modes are converted to controlled messages.
    /// </summary>
    private static byte[] ReadBoundedFile(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var memory = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (memory.Length + read > MaximumDocumentBytes)
                {
                    throw new ControlledReadException(
                        $"Document exceeds the maximum supported size of {MaximumDocumentBytes} bytes.");
                }

                memory.Write(buffer, 0, read);
            }

            return memory.ToArray();
        }
        catch (ControlledReadException)
        {
            throw;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new ControlledReadException("The profile file was not found.");
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            throw new ControlledReadException("The profile file could not be read.");
        }
        catch (ArgumentException)
        {
            throw new ControlledReadException("The profile file path is not valid.");
        }
    }

    private static void TryDeleteTemporaryFile(string temporaryPath)
    {
        try
        {
            File.Delete(temporaryPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The best-effort cleanup must never mask the original failure.
        }
    }

    private static ProfileExportFileResult ExportFailure(string error) =>
        new(false, null, [error]);

    /// <summary>Internal carrier converting expected file failures into controlled import errors.</summary>
    private sealed class ControlledReadException(string message) : Exception(message);
}