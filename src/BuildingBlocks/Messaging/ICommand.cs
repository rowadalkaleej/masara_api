namespace BuildingBlocks.Messaging;

public interface ICommand : IBaseCommand;
public interface ICommand<T> : IBaseCommand;

public interface IBaseCommand;

/// <summary>
/// A command whose failure still commits what the handler saved. The command pipeline normally rolls back
/// on a failed <c>Result</c>; sign-in is the exception, because a refused attempt must still record its
/// security event, failed-attempt count and lockout (and a replayed refresh token its revocation).
/// Use only where the failure itself is something to record.
/// </summary>
public interface ICommitOnFailure;
