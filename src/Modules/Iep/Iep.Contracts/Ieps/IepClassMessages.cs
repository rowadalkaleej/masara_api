using BuildingBlocks.Messaging;

namespace Iep.Contracts.Ieps;

// What the teachers of a student's group see: the accommodations of the Active IEP, and nothing else of it.

public sealed record ClassStudent(Guid Id, string FullNameAr, string? FullNameEn);

/// <param name="Type">As on <see cref="IepAccommodationItem"/>.</param>
/// <param name="Subjects">None when it is for all subjects.</param>
/// <param name="Mark"><c>New</c> or <c>Changed</c> since the caller last looked; null when it is as they saw it.</param>
public sealed record ClassAccommodation(
    IepEntry Accommodation, string Type, bool ForAllSubjects, IReadOnlyList<IepEntry> Subjects, string? Note, string? Mark);

/// <param name="Accommodations">In the order of the six types, then by code.</param>
/// <param name="LastNewsAt">When one of them was added or changed the last time; null when there are none. It is sent back once they were
/// seen.</param>
public sealed record ClassAccommodations(ClassStudent Student, IReadOnlyList<ClassAccommodation> Accommodations, DateTimeOffset? LastNewsAt);

/// <summary>For who teaches the student's group now. Without an Active IEP there are none, and the answer does not say why.</summary>
public sealed record GetClassAccommodationsQuery(Guid StudentId) : IQuery<ClassAccommodations>;

/// <summary>The students in the groups of the caller who have accommodations, but for those whose care team the caller is on. Those with
/// news come first.</summary>
public sealed record ListMyClassAccommodationsQuery : IQuery<IReadOnlyList<ClassAccommodations>>;

/// <param name="LastNewsAt">As it was in what the caller was shown.</param>
public sealed record SeenAccommodations(Guid? StudentId, DateTimeOffset? LastNewsAt);

/// <summary>The caller has seen the accommodations of these students. A student whose group they do not teach is passed over.</summary>
public sealed record MarkClassAccommodationsSeenCommand(IReadOnlyList<SeenAccommodations>? Seen) : ICommand;
