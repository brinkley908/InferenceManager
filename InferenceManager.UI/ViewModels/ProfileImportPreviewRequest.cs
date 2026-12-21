using InferenceManager.Core;

namespace InferenceManager.UI.ViewModels;

/// <summary>
/// The review data for a validated imported profile candidate, presented by
/// the import preview dialog before anything is persisted: the proposed
/// (editable) profile name, the non-blocking compatibility warnings produced
/// by the shared exchange validation, and the ordinary candidate profile
/// itself. The dialog compares the candidate's snapshot against the live
/// settings (including unsaved changes) using the shared comparison engine;
/// API keys are never part of that comparison.
/// </summary>
public sealed record ProfileImportPreviewRequest(
    string SuggestedName,
    IReadOnlyList<string> CompatibilityWarnings,
    ConfigurationProfile ImportedProfile);