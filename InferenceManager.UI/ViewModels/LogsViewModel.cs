using System.Collections.Generic;

namespace InferenceManager.UI.ViewModels;

public sealed class LogsViewModel : SectionViewModel
{
    public LogsViewModel() : base(
        "Logs and Diagnostics",
        "Application and server logs will appear here once logging is implemented. No log data is currently available.",
        new[]
        {
            "Application and inference server log viewing with filtering.",
            "Diagnostic report export with secrets redacted.",
            "Backend capability and command-line validation results.",
        })
    {
    }
}