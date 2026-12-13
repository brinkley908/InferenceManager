namespace InferenceManager.Infrastructure.Linux;

/// <summary>
/// Linux-specific default directory conventions for backend and model
/// discovery. Nothing in the Core project references this assembly, which
/// keeps the application logic platform-independent.
/// </summary>
public static class LinuxDefaultPaths
{
    /// <summary>Root of the current user's home directory.</summary>
    public static string HomeDirectory =>
        Environment.GetEnvironmentVariable("HOME")
        ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>
    /// Conventional location where llama.cpp backends are installed
    /// (LM Studio extension layout). Not AIGEN10-specific.
    /// </summary>
    public static string BackendExtensionsDirectory =>
        System.IO.Path.Combine(HomeDirectory, ".lmstudio", "extensions", "backends");
}