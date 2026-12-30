namespace BuildingBlocks.Validation;

/// <summary>The bound of every read of names by ids: as many as the address of a request can hold.</summary>
internal static class NamesByIds
{
    public const int Max = 100;
    public const string TooManyCode = "validation.invalid";
    public static readonly string TooManyMessage = $"A list of at most {Max}.";
}
