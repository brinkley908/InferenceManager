namespace InferenceManager.Core;

/// <summary>
/// Lifecycle state of the managed inference server.
/// </summary>
public enum ServerState
{
    Unknown = 0,
    Stopped = 1,
    Starting = 2,
    Running = 3,
    Stopping = 4,
    Failed = 5,
}