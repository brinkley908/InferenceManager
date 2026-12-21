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
    /// Windows reserved device names (CON, PRN, AUX, NUL, CLOCK$ and the
    /// COM0–COM9 / LPT0–LPT9 families) are refused as file names even with
    /// an extension. Compared case-insensitively against the base name that
    /// precedes the first dot, so suggestions remain portable to Windows.
    /// </summary>
    private static readonly HashSet<string> ReservedWindowsDeviceNames =
        CreateReservedWindowsDeviceNames();

    private static HashSet<string> CreateReservedWindowsDeviceNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "CON", "PRN", "AUX", "NUL", "CLOCK$",
        };
        for (var number = 0; number <= 9; number++)
        {
            names.Add("COM" + number.ToString());
            names.Add("LPT" + number.ToString());
        }

        return names;
    }

    /// <summary>
    /// Suggests a filesystem-safe default file name for exporting the named
    /// profile: characters that are invalid in file names on the current
    /// platform become underscores, surrounding whitespace and trailing dots
    /// (which Windows would silently drop or reject) are removed, Windows
    /// reserved device names are prefixed so they remain usable, the result
    /// is length-bounded at Unicode scalar (text-element) boundaries so a
    /// surrogate pair is never split, and the ".json" extension is always
    /// appended. The suggestion is only a default — the user still chooses
    /// the final destination through the native save picker, and every
    /// destination protection in <see cref="ExportProfileToFile"/> still
    /// applies.
    /// </summary>
    public static string SuggestExportFileName(string? profileName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string((profileName ?? string.Empty)
            .Select(character => invalid.Contains(character) ? '_' : character)
            .ToArray())
            .Trim()
            .TrimEnd('.', ' ');

        // Windows reserves device names regardless of extension ("CON.json"
        // still names a device), so prefix any reserved base name. The
        // protective prefix is decided before truncation so the stem,
        // including the prefix, never exceeds 80 UTF-16 code units.
        var dot = cleaned.IndexOf('.');
        var baseName = dot >= 0 ? cleaned[..dot] : cleaned;
        var needsReservedPrefix = ReservedWindowsDeviceNames.Contains(baseName);

        // The stem limit covers the protective prefix: 79 characters plus
        // the prefix total 80.
        var limit = needsReservedPrefix ? 79 : 80;
        if (cleaned.Length > limit)
        {
            // Truncate at a Unicode scalar boundary: never leave a lone
            // high surrogate at the cut position.
            var cut = limit;
            if (char.IsHighSurrogate(cleaned[cut - 1]))
            {
                cut--;
            }

            cleaned = cleaned[..cut].TrimEnd('.', ' ');
        }

        if (cleaned.Length == 0)
        {
            cleaned = "profile";
        }

        if (needsReservedPrefix)
        {
            cleaned = "_" + cleaned;
        }

        return cleaned + ".json";
    }

    /// <summary>
    /// Validates a user-supplied export file name and constructs the exact
    /// destination path inside the selected folder. Only a single file name
    /// is accepted: absolute paths, directory separators (both '/' and '\'),
    /// traversal components and characters that are invalid in file names on
    /// the current platform are rejected with a clear message. Spaces,
    /// Unicode text, '#' and literal percent sequences are preserved
    /// untouched. A ".json" extension is appended automatically when
    /// absent, an existing ".json" extension is preserved, and any other
    /// explicit extension is rejected. The resolved destination's parent
    /// directory is verified to be the selected folder, with correct
    /// handling of trailing separators and filesystem roots. This never
    /// creates, reads or modifies any file —
    /// the destination's protections in <see cref="ExportProfileToFile"/>
    /// (protected application-data destinations, explicit overwrite
    /// authorisation, atomic write) still apply to the returned path.
    /// </summary>
    /// <exception cref="ArgumentException">The folder or file name is not acceptable.</exception>
    public static string ResolveExportDestination(string? folderPath, string? fileName)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            throw new ArgumentException("A destination folder is required.");
        }

        string folderFull;
        try
        {
            folderFull = Path.GetFullPath(folderPath);
        }
        catch (ArgumentException)
        {
            throw new ArgumentException("The selected destination folder is not valid.");
        }

        if (!Directory.Exists(folderFull))
        {
            throw new ArgumentException("The selected destination folder does not exist.");
        }

        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new ArgumentException("A file name is required.");
        }

        var name = fileName.Trim();

        // A single file name only: separators of either kind, rooted paths and
        // traversal components are refused. The traversal check matters even
        // without separators: ".." as a bare name would resolve to the parent
        // directory once combined.
        if (name.IndexOf('/') >= 0 || name.IndexOf('\\') >= 0 || name.IndexOf(Path.DirectorySeparatorChar) >= 0
                || Path.IsPathRooted(name) || name is "." or "..")
        {
            throw new ArgumentException("Enter a single file name only — paths, directory separators and traversal are not accepted.");
        }

        // Characters that are invalid in file names on the current platform
        // (which also covers control characters) are refused.
        var invalid = Path.GetInvalidFileNameChars();
        if (name.Any(character => invalid.Contains(character)))
        {
            throw new ArgumentException("The file name contains characters that are not valid in file names.");
        }

        // Require the exchange extension: append it when absent, preserve an
        // existing .json extension and reject any other explicit extension.
        // A file name consisting solely of the extension is refused.
        if (string.Equals(name, ".json", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The file name must include a name before the .json extension.");
        }

        var extension = Path.GetExtension(name);
        if (string.IsNullOrEmpty(extension))
        {
            name += ".json";
        }
        else if (!extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The export file name must use the .json extension.");
        }

        string destination;
        try
        {
            destination = Path.GetFullPath(Path.Combine(folderFull, name));
        }
        catch (ArgumentException)
        {
            throw new ArgumentException("The file name is not valid.");
        }

        // Defence in depth: the resolved destination's parent directory must
        // be the selected folder. Comparing normalised parent directories is
        // root-aware: Path.GetFullPath strips trailing separators from the
        // folder (except for a filesystem root) and Path.GetDirectoryName
        // resolves them back consistently, so folders ending in a separator
        // and filesystem roots are handled correctly.
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var destinationParent = Path.GetDirectoryName(destination);
        // Path.GetFullPath keeps a trailing separator on the supplied folder
        // while Path.GetDirectoryName never returns one (except for a root),
        // so both sides are normalised before comparison.
        if (string.IsNullOrEmpty(destinationParent)
                || !string.Equals(
                    TrimTrailingDirectorySeparator(destinationParent),
                    TrimTrailingDirectorySeparator(folderFull),
                    comparison))
        {
            throw new ArgumentException("The resolved destination is outside the selected folder.");
        }

        return destination;
    }

    private static string TrimTrailingDirectorySeparator(string path) =>
        path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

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