using SharedKernel;

namespace Iep.Domain.Ieps;

/// <summary>The two medical texts of an IEP, which have different readers. An IEP has a row once one of them was written.</summary>
internal sealed class MedicalSupport : IAuditable
{
    private MedicalSupport()
    {
    }

    public Guid IepId { get; private set; }

    /// <summary>What staff need to know: for everyone who reads the IEP.</summary>
    [AuditIgnore]
    public string? StaffNote { get; private set; }

    /// <summary>Names and doses, for fewer readers than the IEP has. They never go into the history or an event.</summary>
    [AuditIgnore]
    public string? Medications { get; private set; }

    public static MedicalSupport Of(Guid iepId) => new() { IepId = iepId };

    public MedicalSupport CarryTo(Guid iepId) => new() { IepId = iepId, StaffNote = StaffNote, Medications = Medications };

    /// <param name="text">Null for none.</param>
    public IReadOnlyList<IepChange> ChangeStaffNote(string? text)
    {
        IReadOnlyList<IepChange> changes = ServiceValue.Changed([ServiceValue.Of("staffNote", StaffNote)], [ServiceValue.Of("staffNote", text)], of: null);
        StaffNote = text;
        return changes;
    }

    /// <param name="text">Null for none.</param>
    /// <returns>Whether it changed, and not what: the readers of the history may not know.</returns>
    public bool ChangeMedications(string? text)
    {
        bool changes = text != Medications;
        Medications = text;
        return changes;
    }
}
