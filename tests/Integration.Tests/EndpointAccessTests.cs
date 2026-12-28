using BuildingBlocks;
using BuildingBlocks.Scope;
using BuildingBlocks.Web.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Tests;

/// <summary>
/// Who may call each route, over every route of the host (architecture rules 12 and 14): it needs a permission, or it is in
/// one of the two lists below. A route that needs only a sign-in leaves the check to its handler, so it is added here once
/// somebody has seen that check.
/// </summary>
[Collection(ApiCollection.Name)]
[Trait("Category", "Lists")]
public sealed class EndpointAccessTests(ApiFactory factory)
{
    private static readonly string[] Anonymous =
    [
        "Configuration.GetPublicSettings", "Identity.ForgotPassword", "Identity.Login", "Identity.LoginWithPhone",
        "Identity.LoginWithPhoneCode", "Identity.Logout", "Identity.Refresh", "Identity.RequestSignInCode", "Identity.ResetPassword",
        "/health", "/openapi/{documentName}.json", "/scalar/{documentName?}", "/scalar/favicon.svg", "/scalar/scalar.aspnetcore.js",
        "/scalar/scalar.js",
    ];

    private static readonly string[] SignInOnly =
    [
        // The caller's own account, sessions and notifications.
        "Identity.ChangePassword", "Identity.GetMe", "Identity.GetMyBranches", "Identity.GetMyImage", "Identity.GetMyPermissions",
        "Identity.GetMySpecialEducationScope", "Identity.ListMySessions", "Identity.RemoveMyImage", "Identity.RevokeMySession",
        "Identity.SetMyImage", "Identity.UpdateMe", "Notifications.MarkAllRead", "Notifications.MarkRead", "Notifications.Mine",

        // Only what the caller may see: the handler leaves out the branches they have no permission in.
        "Configuration.GetEffectiveSettings", "Education.Home", "Students.Home",

        // Lists that are the same for everyone and hold nothing about a person.
        "Students.ListEducationLevels", "Students.ListGeneralGrades", "Students.ListMasteryLevels", "Students.ListNationalities",

        // The handler, or the command's own permission, is checked in the branch of the student or of the route.
        "Branches.AddTimeOff", "Students.AddGuardian", "Students.AddPreviousSchool", "Students.AddSibling", "Students.ApproveScoreSheet",
        "Students.ApproveYearResult", "Students.ChangeIdNumber", "Students.Enrol", "Students.Get", "Students.GetFamily",
        "Students.GetGroupResults", "Students.GetPhoto", "Students.GetResults", "Students.GetScoreSheet", "Students.List",
        "Students.ListAssigned", "Students.ListEnrolments", "Students.ListGuardians", "Students.ListPreviousSchools",
        "Students.ListScoreSheetSubjects", "Students.MoveEnrolment", "Students.PublishScoreSheet", "Students.PublishYearResult",
        "Students.Register", "Students.Relations", "Students.RemoveGuardian", "Students.RemovePhoto", "Students.RemovePreviousSchool",
        "Students.RemoveSibling", "Students.RequestIdChangeCode", "Students.SaveScoreSheet", "Students.SaveYearResult", "Students.SetPhoto",
        "Students.SetStatus", "Students.SubmitScoreSheet", "Students.Transfer", "Students.Update", "Students.UpdateFamily",
        "Students.UpdateGuardian", "Students.UpdatePreviousSchool", "Students.WithdrawEnrolment",

        // The handler goes by who the caller is for the student: care team, Supervisor, manager or guardian.
        "Diagnosis.AcceptGuardianUpload", "Diagnosis.AcceptReferral", "Diagnosis.AddCareTeamMember", "Diagnosis.AddMedicalDiagnosis",
        "Diagnosis.AddSectionChecklist", "Diagnosis.AddSectionItems", "Diagnosis.AnswerParentItems",
        "Diagnosis.ApproveEducationalDiagnosis", "Diagnosis.AssignSection", "Diagnosis.AttachMedicalFile",
        "Diagnosis.CancelEducationalDiagnosis", "Diagnosis.ChooseParentItems", "Diagnosis.ChooseTellGuardian", "Diagnosis.DeclineReferral",
        "Diagnosis.GetCareTeam", "Diagnosis.GetDiagnosisReview", "Diagnosis.GetEducationalDiagnosis",
        "Diagnosis.GetGuardianDiagnosis", "Diagnosis.GetGuardianDiagnosisPage", "Diagnosis.GetParentItems",
        "Diagnosis.GetReDiagnosisOptions", "Diagnosis.GetReferral", "Diagnosis.GetReportMark", "Diagnosis.GetSection",
        "Diagnosis.GetStudentDiagnosisPage", "Diagnosis.ListAskedParentItems", "Diagnosis.ListCareTeamCandidates",
        "Diagnosis.ListChecklistOptions", "Diagnosis.ListChildrenToAnswerFor", "Diagnosis.ListConsentOpenings", "Diagnosis.ListEducationalDiagnoses",
        "Diagnosis.ListItemOptions", "Diagnosis.ListMedicalFileOpenings", "Diagnosis.ListMyCareTeamStudents",
        "Diagnosis.ListMyGuardianUploads", "Diagnosis.ListMyReferrals", "Diagnosis.ListMySections", "Diagnosis.ListOutsideReportOpenings",
        "Diagnosis.ListReferrals", "Diagnosis.ListSectionAssignees", "Diagnosis.ListSectionOptions", "Diagnosis.ListSectionsToReassign",
        "Diagnosis.ListToolOptions", "Diagnosis.ListUncoveredCareTeams", "Diagnosis.ListWaitingUploads", "Diagnosis.MarkNoLongerApplies",
        "Diagnosis.OpenConsentFile", "Diagnosis.OpenGuardianMedicalFile", "Diagnosis.OpenGuardianUpload", "Diagnosis.OpenMedicalFile", "Diagnosis.OpenOutsideReport",
        "Diagnosis.PickSection", "Diagnosis.RemoveCareTeamMember", "Diagnosis.RemoveSectionItem", "Diagnosis.ReturnSection",
        "Diagnosis.SaveConsent", "Diagnosis.SaveOutsideReport", "Diagnosis.SaveSection", "Diagnosis.SaveStudentFacts",
        "Diagnosis.SendGuardianUpload", "Diagnosis.SendReferral", "Diagnosis.SetGuardianVisibilityOfEducationalDiagnosis",
        "Diagnosis.SetGuardianVisibilityOfMedicalDiagnosis", "Diagnosis.SetGuardianVisibilityOfMedicalFile",
        "Diagnosis.SetGuardianVisibilityOfSection", "Diagnosis.SetReDiagnosisDueDate", "Diagnosis.SetReportExpectation",
        "Diagnosis.SetWeakPointLine", "Diagnosis.SignSection", "Diagnosis.StartReDiagnosis",

        // The IEP goes by who the caller is for the student too.
        "Iep.AddIepObjective", "Iep.AddPresentLevel", "Iep.ChangeIepObjective", "Iep.ChangeResponsible", "Iep.CorrectBaseline", "Iep.GetIepObjectiveOffer",
        "Iep.StopIepObjective", "Iep.RemoveIepObjective", "Iep.WritePendingObjective", "Iep.RewordPendingObjective", "Iep.ApprovePendingObjective",
        "Iep.RejectPendingObjective", "Iep.ListMyPendingObjectives", "Iep.GetObjectiveChart", "Iep.MasterIepObjective", "Iep.ReopenIepObjective",
        "Iep.ChangeFamilyPriorities", "Iep.ChangeIepSettings", "Iep.ChangePresentLevel", "Iep.ChangeStudentViews", "Iep.ChooseIepAgeRange",
        "Iep.GetIep", "Iep.GetIepHistory", "Iep.GetIepSetUpOptions", "Iep.ListStudentIeps", "Iep.StartIep", "Iep.SwitchIepTemplate",
        "Iep.AddSessionService", "Iep.AddSupportService", "Iep.ApproveSuggestion", "Iep.ChangeMedications", "Iep.ChangeServiceProvider",
        "Iep.ChangeSessionService", "Iep.ChangeStaffMedicalNote", "Iep.ChangeSupportService", "Iep.EndSessionService", "Iep.EndSupportService",
        "Iep.GetIepServiceOffer", "Iep.ListIepBranchStaff", "Iep.RejectSuggestion", "Iep.RemoveSessionService", "Iep.RemoveSupportService",
        "Iep.SetTotalSessions", "Iep.SuggestSupportService",
        "Iep.AddIepAccommodation", "Iep.AddIepSessionForm", "Iep.AttachClassTimetable", "Iep.ChangeIepAccommodation", "Iep.ChooseIepPlacement",
        "Iep.GetIepAccommodationOffer", "Iep.GetIepSessionFormOffer", "Iep.ListClassTimetableOpenings", "Iep.OpenClassTimetable",
        "Iep.RemoveIepAccommodation", "Iep.RemoveIepSessionForm", "Iep.SuggestIepAccommodation",
        "Iep.AddConsultation", "Iep.AddFamilyPractice", "Iep.AddIepBehaviour", "Iep.AddIepSection", "Iep.AddTransitionAction",
        "Iep.ChangeFamilyPractice", "Iep.ChangeFamilyRole", "Iep.ChangeIepBehaviour", "Iep.ChangeTransitionAction", "Iep.ChangeTransitionPlan",
        "Iep.CorrectConsultation", "Iep.RemoveConsultation", "Iep.RemoveFamilyPractice", "Iep.RemoveIepBehaviour", "Iep.RemoveIepSection",
        "Iep.RemoveTransitionAction", "Iep.RemoveTransitionPlan", "Iep.TickTransitionAction", "Iep.OpenDoneMarkPhoto",
        "Iep.ActivateIep", "Iep.AttachMeetingCopy", "Iep.ChangeGuardianView", "Iep.GetIepActivation", "Iep.ListMeetingCopyOpenings",
        "Iep.OpenMeetingCopy", "Iep.RecordTeamMeeting",
        "Iep.CancelIep", "Iep.ChangeIepEndDate", "Iep.CompleteIep", "Iep.MakeDraftIep",
        "Iep.CarryObjectivesOver", "Iep.DeleteDraftIep", "Iep.GetIepCarryOver", "Iep.GetIepNewDraft", "Iep.PrepareNextIep", "Iep.ReopenIep",
        "Iep.GetGuardianIep", "Iep.ListIepPrintings", "Iep.PrintIep", "Iep.ShowCancelledIep",
        "Iep.AttachReviewFile", "Iep.CorrectIepReview", "Iep.ListReviewFileOpenings", "Iep.OpenReviewFile", "Iep.RecordIepReview",
        "Iep.RemoveIepReview", "Iep.WriteReviewView",
        "Iep.AddExtraSession", "Iep.GetIepSessions", "Iep.ListMySessions", "Iep.ListUndatedSessions", "Iep.SetPlannedDate",
        "Iep.GetMyToday", "Iep.GetMyWeek", "Iep.GetSessionGroup", "Iep.StartSessionGroup",
        "Iep.CompleteSession", "Iep.GetSession", "Iep.ListMySessionsNeedingAction", "Iep.RecordSession", "Iep.SignSession", "Iep.StartSession",
        "Iep.UndoSessionStart", "Iep.AcceptSessionChange", "Iep.ChangeSession", "Iep.ListGuardianSessions", "Iep.MarkSessionNotHeld",
        "Iep.RejectSessionChange", "Iep.SetSessionBack", "Iep.SetSessionGuardianView", "Iep.SetSubstitute",
        "Iep.GetClassAccommodations", "Iep.ListMyClassAccommodations", "Iep.MarkClassAccommodationsSeen",
        "Iep.CreateProgressReport", "Iep.DiscardProgressReport", "Iep.GetProgressReport", "Iep.ListProgressReports", "Iep.ListReportsToPublish",
        "Iep.PublishProgressReport", "Iep.MakeReportVersion", "Iep.WithdrawProgressReport", "Iep.WriteReportComment", "Iep.WriteReportNote", "Iep.WriteReportObjectiveComment",
        "Iep.ListGuardianReports", "Iep.ListUnopenedReports", "Iep.OpenGuardianReport",

        // Conversations go by who the caller is, not by a permission.
        "Conversations.BranchInbox", "Conversations.Close", "Conversations.CountWaiting", "Conversations.DeleteMessage", "Conversations.EditMessage", "Conversations.Get",
        "Conversations.GetAttachment", "Conversations.GetAudit", "Conversations.GetResponseTime", "Conversations.HideMessage",
        "Conversations.Live", "Conversations.Read", "Conversations.SetResponseTime", "Conversations.Type", "Conversations.WriteMessage",
        "Conversations.WriteMessageWithFiles", "Conversations.Added", "Conversations.AddMember", "Conversations.ListMemberCandidates",
        "Conversations.RemoveMember", "Conversations.SetMemberPermission", "Conversations.Hide", "Conversations.ListMoveCandidates", "Conversations.Move",
        "Conversations.GetActivityOffer", "Conversations.MarkActivityDone", "Conversations.MarkActivityDoneWithPhoto", "Conversations.OpenActivityRequest",
        "Conversations.RemoveDoneMark", "Conversations.OpenReportDiscussion", "Conversations.LinkReport", "Conversations.RemoveReportLink",
    ];

    [Fact]
    public void EveryRoute_NeedsAPermission_OrIsListed()
    {
        ILookup<Access, string> routes = Routes().ToLookup(AccessOf, NameOf);

        Assert.NotEmpty(routes[Access.Permission]);
        AssertSame(Anonymous, routes[Access.Anonymous], "is open to everybody");
        AssertSame(SignInOnly, routes[Access.SignIn], "needs a sign-in but no permission");
    }

    [Fact]
    public void EveryPermissionThatIsAskedFor_IsDeclaredByAModule()
    {
        HashSet<string> declared = [.. factory.Services.GetServices<IModulePermissions>().SelectMany(m => m.Permissions).Select(p => p.Code)];
        IEnumerable<string> byRoutes = Routes().SelectMany(r => PermissionsOf(r).Select(p => $"{p} ({NameOf(r)})"));
        IEnumerable<string> byMessages = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => a.GetName().Name!.EndsWith(".Contracts", StringComparison.Ordinal))
            .SelectMany(ScopeRegistrationCheck.MessageTypesIn)
            .Select(t => (Type: t, Asked: t.GetCustomAttributes(typeof(RequiresPermissionAttribute), false).Cast<RequiresPermissionAttribute>().SingleOrDefault()))
            .Where(x => x.Asked is not null).Select(x => $"{x.Asked!.Permission} ({x.Type.Name})");

        string[] asked = [.. byRoutes, .. byMessages];

        Assert.Contains(asked, a => a.EndsWith("Query)", StringComparison.Ordinal));
        Assert.All(asked, a => Assert.Contains(a[..a.IndexOf(' ', StringComparison.Ordinal)], declared));
    }

    [Fact]
    public void ARouteWithoutAPermission_IsFound()
    {
        Assert.Equal(Access.SignIn, AccessOf(Route()));
        Assert.Equal(Access.SignIn, AccessOf(Route(new AuthorizeAttribute())));
        Assert.Equal(Access.Anonymous, AccessOf(Route(new HasPermissionAttribute("a.b"), new AllowAnonymousAttribute())));
        Assert.Equal(Access.Permission, AccessOf(Route(new AuthorizeAttribute(), new HasPermissionAttribute("a.b"))));
        Assert.Equal(["a.b", "a.c", "a.d"], PermissionsOf(Route(new HasPermissionAttribute("a.b"), new HasAnyPermissionAttribute("a.c", "a.d"))));
    }

    private enum Access { Anonymous, SignIn, Permission }

    private IEnumerable<RouteEndpoint> Routes() => factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>();

    /// <summary>A route that declares nothing needs a sign-in, by the host's fallback policy.</summary>
    private static Access AccessOf(RouteEndpoint route) =>
        route.Metadata.GetMetadata<IAllowAnonymous>() is not null ? Access.Anonymous
        : PermissionsOf(route).Any() ? Access.Permission
        : Access.SignIn;

    private static IEnumerable<string> PermissionsOf(RouteEndpoint route) =>
        [
            .. route.Metadata.GetOrderedMetadata<HasPermissionAttribute>().Select(p => p.Permission),
            .. route.Metadata.GetOrderedMetadata<HasAnyPermissionAttribute>().SelectMany(p => p.Permissions),
        ];

    private static string NameOf(RouteEndpoint route) => route.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName ?? route.RoutePattern.RawText!;

    private static RouteEndpoint Route(params object[] metadata) =>
        new(_ => Task.CompletedTask, RoutePatternFactory.Parse("/x"), 0, new EndpointMetadataCollection(metadata), "x");

    private static void AssertSame(string[] listed, IEnumerable<string> found, string what)
    {
        string[] routes = [.. found];
        string[] problems =
        [
            .. routes.Except(listed).Order(StringComparer.Ordinal).Select(r => $"{r} {what}. Give it a permission, or check its handler and add it to the list."),
            .. listed.Except(routes).Order(StringComparer.Ordinal).Select(r => $"{r} is in the list, but no such route {what}."),
        ];
        Assert.True(problems.Length == 0, string.Join(Environment.NewLine, problems));
    }
}
