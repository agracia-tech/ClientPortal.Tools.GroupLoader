namespace GroupLoader;

/// <summary>
/// Stops the run with a plain message for the person running the tool. Program prints the message and exits
/// with code 1. Thrown before anything is written whenever possible.
/// </summary>
internal sealed class StopRunException(string message) : Exception(message);
