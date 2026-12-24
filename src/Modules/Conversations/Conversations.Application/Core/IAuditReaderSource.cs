namespace Conversations.Application.Core;

/// <summary>Knows who reads the audit of every conversation without taking part in it. The audit is all they get.</summary>
internal interface IAuditReaderSource
{
    /// <summary>Whether the signed-in user is one of them.</summary>
    Task<bool> IncludesCallerAsync(CancellationToken ct);
}
