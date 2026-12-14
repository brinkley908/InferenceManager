using System.Text.RegularExpressions;

namespace InferenceManager.Core;

/// <summary>
/// Content-based classification of inference server output lines. llama.cpp
/// writes many ordinary informational messages and warnings to stderr, so the
/// stderr stream alone must never be treated as an error. Classification is
/// deliberately conservative: only clearly error-bearing content is classified
/// as <see cref="ServerLogCategory.Error"/>.
/// </summary>
public static class ServerLogClassifier
{
    private static readonly Regex ErrorPattern = new(
        @"\b(error|errors|errored|failed|failure|fatal|exception|invalid|unauthorized|forbidden|refused|crash(?:ed)?|abort(?:ed)?)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    private static readonly Regex WarningPattern = new(
        @"\b(warn(?:ing)?|deprecated|deprecat(?:ed|ion)|fallback|falling back|unable|missing|skipping|insufficient|overflow|exceed(?:s|ed|ing)?)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    /// <summary>
    /// Classifies one output line by its content. Never throws: an unexpectedly
    /// pathological line falls back to <see cref="ServerLogCategory.Informational"/>.
    /// </summary>
    public static ServerLogCategory Classify(ServerLogStream stream, string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return ServerLogCategory.Informational;
        }

        try
        {
            if (ErrorPattern.IsMatch(text))
            {
                return ServerLogCategory.Error;
            }

            if (WarningPattern.IsMatch(text))
            {
                return ServerLogCategory.Warning;
            }
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            // Defensive: classification must never fault log capture.
        }

        return ServerLogCategory.Informational;
    }
}