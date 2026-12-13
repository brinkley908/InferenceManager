namespace InferenceManager.Core;

/// <summary>
/// Removes secrets (such as the API key) from log lines before they are
/// displayed or persisted. Redaction is ordinal and case-sensitive so it
/// matches the exact configured secret value.
/// </summary>
public static class SecretRedactor
{
    /// <summary>
    /// Replaces every occurrence of each known secret with
    /// <see cref="LaunchCommandBuilder.RedactedSecret"/>.
    /// </summary>
    public static string Redact(string? text, params string?[] secrets)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text ?? string.Empty;
        }

        var result = text;
        foreach (var secret in secrets)
        {
            if (!string.IsNullOrEmpty(secret) && result.Contains(secret, StringComparison.Ordinal))
            {
                result = result.Replace(secret, LaunchCommandBuilder.RedactedSecret, StringComparison.Ordinal);
            }
        }

        return result;
    }
}