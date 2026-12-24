namespace Conversations.Infrastructure;

/// <summary>Marks a class of which the host has one instance, shared by all requests: it keeps its state in memory, and
/// may not depend on anything of a request.</summary>
internal interface ISharedByHost;
