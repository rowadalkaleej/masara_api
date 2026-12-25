using System.Buffers.Binary;
using System.Security.Cryptography;
using BuildingBlocks.Definitions;

namespace Catalog.Application.Features.Checklists;

/// <summary>
/// The version of a checklist as one number: of its entry, of its current version and of every entry its items are read
/// from. A row version of PostgreSQL is the id of the transaction that wrote it, and those are given out when a transaction
/// starts, not when it commits: a change can come in with a lower number than one that was read before it. So the number is
/// made from all of them, and is another one whichever of them changes.
/// </summary>
internal static class ChecklistStamp
{
    /// <param name="entries">In any order; one can be there twice.</param>
    public static uint Of(uint checklist, uint version, IEnumerable<ReferenceDefinition> entries) =>
        Of(checklist, version, entries.Select(e => (e.Id, e.Version)));

    public static uint Of(uint checklist, uint version, IEnumerable<(Guid Id, uint Version)> entries)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(BitConverter.GetBytes(checklist));
        hash.AppendData(BitConverter.GetBytes(version));
        foreach ((Guid id, uint row) in entries.Distinct().OrderBy(e => e.Id))
        {
            hash.AppendData(id.ToByteArray());
            hash.AppendData(BitConverter.GetBytes(row));
        }

        return BinaryPrimitives.ReadUInt32LittleEndian(hash.GetHashAndReset());
    }
}
