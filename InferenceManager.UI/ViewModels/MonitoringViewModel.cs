using System.Collections.Generic;

namespace InferenceManager.UI.ViewModels;

public sealed class MonitoringViewModel : SectionViewModel
{
    public MonitoringViewModel() : base(
        "Monitoring",
        "Live performance charts will be displayed here once monitoring is implemented. No data is currently being collected.",
        new[]
        {
            "Real-time GPU and CPU utilisation charts.",
            "Generation and prompt processing throughput over time.",
            "Context overflow and recovery events.",
            "Inference request and slot activity.",
        })
    {
    }
}