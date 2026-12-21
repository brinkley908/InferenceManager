using InferenceManager.Core;

namespace InferenceManager.UI.ViewModels;

/// <summary>
/// The testable acceptance/cancellation decision logic behind the
/// controlled export destination dialog (9e.2b.5). The validated candidate
/// path is kept strictly separate from the explicitly accepted destination:
/// <see cref="AcceptedDestination"/> stays null through every validation,
/// folder change and cancellation, and is populated only by
/// <see cref="Accept"/> following a successful revalidation. Every
/// cancellation path (<see cref="Cancel"/> — used by Cancel, Escape and
/// window closure) leaves or resets it to null, so no dismissal can ever
/// trigger a file write, replacement or overwrite confirmation.
/// </summary>
public sealed class ExportDestinationSelection
{
    private string? _folderPath;
    private string? _fileName;
    private string? _candidateDestination;
    private string? _validationIssue;

    /// <summary>
    /// The explicitly accepted destination path. Set only by
    /// <see cref="Accept"/> when the candidate validates; null on every
    /// cancellation path.
    /// </summary>
    public string? AcceptedDestination { get; private set; }

    /// <summary>
    /// The controlled validation message for the current folder/file name,
    /// or null when the candidate is acceptable.
    /// </summary>
    public string? ValidationIssue => _validationIssue;

    /// <summary>The currently selected destination folder, as last set.</summary>
    public string? FolderPath => _folderPath;

    /// <summary>
    /// The validated candidate destination path, or null while invalid.
    /// Validation never populates <see cref="AcceptedDestination"/>.
    /// </summary>
    public string? CandidateDestination => _validationIssue is null ? _candidateDestination : null;

    /// <summary>Replaces the selected folder and revalidates the file name against it.</summary>
    public void SetFolder(string? folderPath)
    {
        _folderPath = folderPath;
        Revalidate();
    }

    /// <summary>Replaces the entered file name and revalidates it.</summary>
    public void SetFileName(string? fileName)
    {
        _fileName = fileName;
        Revalidate();
    }

    /// <summary>
    /// Explicit acceptance: revalidates the current folder and file name and,
    /// only when they are acceptable, records the candidate as the accepted
    /// destination. Returns the accepted path, or null when invalid —
    /// acceptance can never succeed through validation alone.
    /// </summary>
    public string? Accept()
    {
        Revalidate();
        if (_validationIssue is null)
        {
            AcceptedDestination = _candidateDestination;
        }
        else
        {
            // A failed acceptance can never retain — or return — an earlier
            // accepted destination: failed validation always yields null.
            AcceptedDestination = null;
        }

        return AcceptedDestination;
    }

    /// <summary>
    /// Records a cancellation (Cancel button, Escape key or window closure):
    /// any accepted destination is cleared, so no dismissal can produce a
    /// file write.
    /// </summary>
    public void Cancel() => AcceptedDestination = null;

    private void Revalidate()
    {
        // Any change to the folder or the file name invalidates a previous
        // acceptance: only successful explicit acceptance stands.
        AcceptedDestination = null;

        try
        {
            _candidateDestination = ConfigurationProfileExchange.ResolveExportDestination(_folderPath, _fileName);
            _validationIssue = null;
        }
        catch (ArgumentException e)
        {
            _candidateDestination = null;
            _validationIssue = e.Message;
        }
    }
}