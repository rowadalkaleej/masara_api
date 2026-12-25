namespace Identity.Contracts.Access;

/// <summary>One of the two sides of the app a person works in, by the kind of role they hold: <c>staff</c> (every role
/// except Parent) or <c>guardian</c> (the Parent role). It decides what the app shows, never what the API allows.</summary>
public enum Portal
{
    Staff,
    Guardian,
}
