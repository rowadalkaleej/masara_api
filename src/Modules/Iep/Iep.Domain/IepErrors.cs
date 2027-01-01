using Iep.Domain.Sessions;
using SharedKernel;

namespace Iep.Domain;

internal static class IepErrors
{
    public static readonly Error StudentNotFound = Error.NotFound("iep.students.not_found", "The student was not found.");
    public static readonly Error IepNotFound = Error.NotFound("iep.ieps.not_found", "The IEP was not found.");
    public static readonly Error IepSupervisorOnly = Error.Forbidden("iep.ieps.supervisor_only", "Only a Supervisor changes an IEP.");
    public static readonly Error AttentionSupervisorOnly = Error.Forbidden(
        "iep.attention_list.supervisor_only", "Only a Supervisor has the attention list of a branch.");
    public static readonly Error OverviewNotForRole = Error.Forbidden(
        "iep.overview.not_for_role", "The branch overview is for the Supervisors, and for those who manage or coordinate the branch.");
    public static readonly Error IepNotOpen = Error.Conflict("iep.ieps.not_open", "The IEP is no longer open, so nothing in it changes.");
    public static readonly Error StartOnDraftOnly = Error.Conflict("iep.ieps.not_draft", "Only a Draft IEP is set up.");

    /// <summary>The page explains it by "Prepare next IEP", which makes a copy that is a Draft.</summary>
    public static readonly Error TemplateOnDraftOnly = Error.Conflict("iep.ieps.template_draft_only", "Only a Draft IEP gets another template.");
    public static readonly Error AgeRangeNotOffered = Error.BadRequest("iep.ieps.age_range_not_offered", "This is not an active age range.");
    public static readonly Error TemplateNotOffered = Error.BadRequest("iep.ieps.template_not_offered", "This is not an active IEP template.");
    public static readonly Error PresentLevelNotFound = Error.NotFound("iep.present_levels.not_found", "The IEP has no such present level.");
    public static readonly Error PresentLevelAlreadyAdded = Error.Conflict("iep.present_levels.already_added", "The domain has a present level.");
    public static readonly Error DomainNotOffered = Error.BadRequest("iep.present_levels.domain_not_offered", "This is not an active domain.");
    public static readonly Error PointNotFound = Error.NotFound("iep.points.not_found", "The IEP has no such point.");
    public static readonly Error PointHasObjective = Error.Conflict("iep.points.has_objective", "The point has an objective, so it gets no second one.");
    public static readonly Error ObjectiveNotFound = Error.NotFound("iep.objectives.not_found", "The IEP has no such objective.");
    public static readonly Error ObjectiveNotYours = Error.Forbidden("iep.objectives.not_yours", "Only a Supervisor or who is responsible for it changes an objective.");
    public static readonly Error ObjectiveReadOnly = Error.Conflict("iep.objectives.read_only", "A Stopped or Mastered objective no longer changes.");
    public static readonly Error ObjectiveAlreadyAdded = Error.Conflict("iep.objectives.already_added", "The IEP has this objective.");
    public static readonly Error ObjectiveNotOffered = Error.BadRequest("iep.objectives.not_offered", "The catalog does not offer this objective for the student.");
    public static readonly Error ObjectiveNotForPoints = Error.BadRequest("iep.objectives.not_for_points", "The objective is not linked to each of the points.");

    /// <summary>It would be on the IEP while its own point still waits for an objective.</summary>
    public static readonly Error ObjectivePointsNeeded = Error.BadRequest(
        "iep.objectives.points_needed", "The objective is linked to a point that waits for one: name the points it is for.");
    public static readonly Error StrategyNotOffered = Error.BadRequest("iep.objectives.strategy_not_offered", "This is not an active teaching strategy.");
    public static readonly Error ResponsibleWithoutAccess = Error.BadRequest(
        "iep.objectives.responsible_without_access", "Give the objective to a care team member who works in the student's branch.");
    public static readonly Error BaselineOutOfRange = Error.BadRequest("iep.objectives.baseline_out_of_range", "The baseline does not fit how the objective is measured.");
    public static readonly Error BaselineInFuture = Error.BadRequest("iep.objectives.baseline_in_future", "The day of a baseline is not after today.");
    public static readonly Error StopOnActiveOnly = Error.Conflict("iep.objectives.stop_active_only", "Only an objective of an Active IEP is stopped.");
    public static readonly Error RemoveOnDraftOnly = Error.Conflict(
        "iep.objectives.remove_draft_only", "An objective is removed from a Draft IEP only. On an Active one it is stopped.");

    /// <summary>No session was recorded against it, so there is nothing to stop or to master.</summary>
    public static readonly Error ObjectiveIsPending = Error.Conflict(
        "iep.objectives.pending", "A Pending objective is neither stopped nor mastered: it is rejected or withdrawn.");
    public static readonly Error MasterOnActiveOnly = Error.Conflict("iep.objectives.master_active_only", "Only an objective of an Active IEP is mastered.");

    /// <summary>It goes by the status now: a session can have changed it since the page was opened.</summary>
    public static readonly Error MasteryReasonNeeded = Error.Conflict(
        "iep.objectives.mastery_reason_needed", "The mastery rule is not met. Say why the objective is mastered.");
    public static readonly Error ObjectiveNotMastered = Error.Conflict("iep.objectives.not_mastered", "Only a Mastered objective is reopened.");
    public static readonly Error ReviewFlagNotFound = Error.NotFound("iep.review_flags.not_found", "The objective has no such flag.");

    /// <summary>Also for the second of two who dismiss it at once.</summary>
    public static readonly Error ReviewFlagClosed = Error.Conflict("iep.review_flags.closed", "The flag cleared by itself or was dismissed.");
    public static readonly Error ReviewFlagAnswerIsNone = Error.BadRequest(
        "iep.review_flags.answer_changes_nothing", "Change the target or the mastery rule to answer the flag with it.");
    public static readonly Error ObjectiveNotPending = Error.Conflict("iep.objectives.not_pending", "Only the wording of a Pending objective changes.");

    /// <summary>Also for the second of two Supervisors who decide at once.</summary>
    public static readonly Error ObjectiveNotWaiting = Error.Conflict("iep.objectives.not_waiting", "The objective does not wait for a decision.");
    public static readonly Error GoalDomainNotOffered = Error.BadRequest("iep.goals.domain_not_offered", "This is not an active domain.");
    public static readonly Error GoalSubjectNeeded = Error.BadRequest("iep.goals.subject_needed", "A goal of the Academic domain names a subject.");
    public static readonly Error GoalSubjectNotOffered = Error.BadRequest(
        "iep.goals.subject_not_offered", "Only a goal of the Academic domain names a subject, and an active one.");

    /// <summary>Also for who reads the IEP and no Draft of a report.</summary>
    public static readonly Error ReportNotFound = Error.NotFound("iep.reports.not_found", "The progress report was not found.");
    public static readonly Error ReportOnActiveOrCompletedOnly = Error.Conflict(
        "iep.reports.active_or_completed_only", "Only an Active or a Completed IEP has progress reports.");
    public static readonly Error ReportWithoutSession = Error.Conflict("iep.reports.no_session", "No Complete session was held in this period.");
    public static readonly Error ReportRequestNotOffered = Error.BadRequest(
        "iep.reports.request_not_offered", "There is no such report request about this student.");
    public static readonly Error ReportDraftOnly = Error.Conflict("iep.reports.draft_only", "The progress report is no longer a Draft, so it does not change any more.");
    public static readonly Error ReportNotLatestPublished = Error.Conflict(
        "iep.reports.not_latest_published", "Only the published version of a progress report is updated or withdrawn.");

    /// <summary>The system prepares the next version when the IEP ends again.</summary>
    public static readonly Error ReportIepReopened = Error.Conflict(
        "iep.reports.iep_reopened", "The IEP was reopened after this final report. The next version comes when the IEP ends.");
    public static readonly Error ReportNoteNotYours = Error.Forbidden(
        "iep.reports.note_not_yours", "Only who is responsible for the objective or a Supervisor writes a note on it.");
    public static readonly Error ReportNotShown = Error.Conflict("iep.reports.not_shown", "The guardians see nothing of the IEP, so they get no report of it.");
    public static readonly Error ReportCommentNeeded = Error.Conflict("iep.reports.comment_needed", "Write the overall comment before the report is published.");

    /// <summary>A session, the IEP or a text changed since the Supervisor read the report.</summary>
    public static readonly Error ReportContentChanged = Error.Conflict(
        "iep.reports.content_changed", "The report says something else by now. Read it again before it is published.");
    public static readonly Error ServiceNotFound = Error.NotFound("iep.services.not_found", "The IEP has no such service.");
    public static readonly Error ServiceNotOffered = Error.BadRequest("iep.services.not_offered", "This service is not offered to the student.");
    public static readonly Error ServiceModeNotOffered =
        Error.BadRequest("iep.services.mode_not_offered", "The catalog does not offer this service in this way, individual or group.");
    public static readonly Error ServiceEntryOnDraftOnly =
        Error.Conflict("iep.services.entry_draft_only", "On an Active IEP a service stays the same entry. End it and add the right one.");
    public static readonly Error ServiceRemovedOnDraftOnly = Error.Conflict(
        "iep.services.remove_draft_only", "A service is removed from a Draft IEP only. On an Active one it is ended.");
    public static readonly Error ServiceEnded = Error.Conflict("iep.services.ended", "The service has ended, so it gets no other provider and no more sessions.");
    public static readonly Error ProviderNotOnCareTeam =
        Error.BadRequest("iep.services.provider_not_on_care_team", "The provider is not a care team member who works in the student's branch.");
    public static readonly Error SessionNotFound = Error.NotFound("iep.sessions.not_found", "The session was not found.");
    public static readonly Error SessionsOnActiveOnly = Error.Conflict("iep.sessions.active_only", "Only an Active IEP has sessions.");
    public static readonly Error SessionNotPlanned = Error.Conflict("iep.sessions.not_planned", "Only a Planned session allows this.");
    public static readonly Error SessionsAtLimit = Error.Conflict("iep.sessions.at_limit", "The service has as many sessions as a service can have.");
    public static readonly Error SessionDayPast = Error.BadRequest("iep.sessions.day_past", "The day of a session is not before today.");
    public static readonly Error SessionDayNoSchool = Error.BadRequest("iep.sessions.no_school_day", "The branch has no school on this day of the week.");
    public static readonly Error SessionTeacherAbsent = Error.BadRequest(
        "iep.sessions.teacher_absent", "Who holds the session is marked absent on this day.");
    public static readonly Error SessionTeacherFull = Error.BadRequest(
        "iep.sessions.teacher_full", "With this session the day of who holds it is longer than the school day.");
    public static readonly Error SessionStudentFull = Error.BadRequest(
        "iep.sessions.student_full", "With this session the day of the student is longer than the school day.");
    public static readonly Error SessionNotYours = Error.Forbidden("iep.sessions.not_yours", "Only who holds the session or a Supervisor does this.");
    public static readonly Error SessionAlreadyStarted = Error.Conflict("iep.sessions.already_started", "Only a Planned session is started.");

    /// <summary>It is entered as already held on a day that has not come.</summary>
    public static readonly Error SessionDayToCome = Error.Conflict(
        "iep.sessions.day_to_come", "The planned day of the session is still to come, so it was not held on it. Start it, or give it another day.");
    public static readonly Error SessionNotDraft = Error.Conflict("iep.sessions.not_draft", "Only the start of a Draft session is undone.");
    public static readonly Error SessionHasRecord = Error.Conflict(
        "iep.sessions.has_record", "The session has a result, an answer, a file or a note. Clear these before its start is undone.");
    public static readonly Error SessionNotStarted = Error.Conflict("iep.sessions.not_started", "A session is started before it is recorded.");
    public static readonly Error SessionAlreadySigned = Error.Conflict("iep.sessions.already_signed", "The session is signed already. Save and complete it.");
    public static readonly Error SessionNotSigned = Error.Conflict("iep.sessions.not_signed", "Only a session that is signed is completed. Sign it.");
    public static readonly Error SessionIsComplete = Error.Conflict("iep.sessions.complete", "The session is Complete. What it says is changed with a reason.");
    public static readonly Error SessionNotMarkedNotHeld = Error.Conflict(
        "iep.sessions.not_marked_not_held", "Only a session that somebody marked as Not held is set back.");
    public static readonly Error SubstituteIsProvider = Error.BadRequest(
        "iep.sessions.substitute_is_provider", "The provider gives the session already. Name somebody else, or nobody.");
    public static readonly Error SubstituteNotOnCareTeam = Error.BadRequest(
        "iep.sessions.substitute_not_on_care_team", "The substitute is not a care team member who works in the student's branch.");
    public static readonly Error SessionChangeNotFound = Error.NotFound("iep.session_changes.not_found", "The session has no such change.");
    public static readonly Error SessionChangeOnCompleteOnly = Error.Conflict(
        "iep.session_changes.complete_only", "Only a Complete session is changed with a reason. The others are recorded.");

    /// <summary>For a Supervisor too: they decide on it first.</summary>
    public static readonly Error SessionChangeWaits = Error.Conflict(
        "iep.session_changes.waiting", "A change of this session waits for a Supervisor. It is accepted or rejected first.");

    /// <summary>Also for the second of two Supervisors who decide at once.</summary>
    public static readonly Error SessionChangeNotWaiting = Error.Conflict("iep.session_changes.not_waiting", "The change does not wait for a decision.");
    public static readonly Error SessionChangeIsNone = Error.BadRequest("iep.session_changes.nothing_changed", "The record would stay as it is.");
    public static readonly Error SessionQuestionNotFound = Error.NotFound("iep.session_answers.question_not_found", "The session does not ask this question.");
    public static readonly Error SessionAnswersFixed = Error.Conflict(
        "iep.session_answers.complete", "The session is Complete, so the answers to its session forms stay as they are.");
    public static readonly Error SessionFileNotFound = Error.NotFound("iep.session_files.not_found", "The session has no such file.");
    public static readonly Error SessionFileNotYours = Error.Forbidden(
        "iep.session_files.not_yours", "Only who added the file or a Supervisor removes it.");
    public static readonly Error SessionFileType = Error.BadRequest(
        "iep.session_files.file_type", "The file is not of the chosen kind, or its format is not accepted.");
    public static readonly Error SessionFileTooLarge = Error.BadRequest("iep.session_files.file_too_large", "The file is too large for its kind.");

    /// <summary>What was filmed in it can show the other students.</summary>
    public static readonly Error SessionFileOfGroup = Error.Conflict(
        "iep.session_files.held_in_group", "The session was held in a group, so its files are never shown to a guardian.");
    public static readonly Error SessionFileReasonNeeded = Error.BadRequest(
        "iep.session_files.reason_needed", "The session is signed, so removing a file of it needs a reason.");
    public static readonly Error SessionFileRemovalWaits = Error.Conflict(
        "iep.session_files.removal_waiting", "It was proposed to remove this file, and a Supervisor decides on that first.");
    public static readonly Error SessionFileRemovalNotFound = Error.NotFound(
        "iep.session_files.removal_not_found", "The session has no such proposal to remove a file.");

    /// <summary>Also for the second of two Supervisors who decide at once.</summary>
    public static readonly Error SessionFileRemovalNotWaiting = Error.Conflict(
        "iep.session_files.removal_not_waiting", "The proposal to remove the file does not wait for a decision.");
    public static readonly Error RequiredFileNotFound = Error.NotFound(
        "iep.session_files.required_not_found", "No Supervisor requires such a file in this session.");
    public static readonly Error SessionHeldInFuture = Error.BadRequest("iep.sessions.held_in_future", "The held date is not after today.");
    public static readonly Error ResponsibleNotStaff =
        Error.BadRequest("iep.services.responsible_not_staff", "The responsible person is not on the staff of the student's branch.");
    public static readonly Error SuggestCareTeamOnly =
        Error.Forbidden("iep.suggestions.care_team_only", "Only a care team member or a Supervisor suggests something for an IEP.");
    public static readonly Error SuggestionNotFound = Error.NotFound("iep.suggestions.not_found", "The IEP has no such suggestion.");
    public static readonly Error SuggestionDecided = Error.Conflict("iep.suggestions.decided", "The suggestion was already approved or rejected.");
    public static readonly Error AccommodationNotFound = Error.NotFound("iep.accommodations.not_found", "The IEP has no such accommodation.");
    public static readonly Error AccommodationNotOffered =
        Error.BadRequest("iep.accommodations.not_offered", "This accommodation is not offered to the student.");

    /// <summary>Its subjects and its note are edited instead.</summary>
    public static readonly Error AccommodationAlreadyAdded = Error.Conflict("iep.accommodations.already_added", "The IEP has this accommodation.");
    public static readonly Error AccommodationSubjectNotOffered =
        Error.BadRequest("iep.accommodations.subject_not_offered", "One of these is not an active subject.");
    public static readonly Error SessionFormNotFound = Error.NotFound("iep.session_forms.not_found", "The IEP has no such session form.");
    public static readonly Error SessionFormNotOffered = Error.BadRequest("iep.session_forms.not_offered", "This session form is not offered for the IEP.");
    public static readonly Error SessionFormAlreadyAdded = Error.Conflict("iep.session_forms.already_added", "The IEP has this session form.");
    public static readonly Error ClassTimetableNotFound = Error.NotFound("iep.class_timetable.not_found", "The IEP has no such timetable.");
    public static readonly Error ClassTimetableFileType = Error.BadRequest("iep.class_timetable.file_type", "The file must be a PDF, JPEG or PNG.");
    public static readonly Error ClassTimetableTooLarge = Error.BadRequest("iep.class_timetable.file_too_large", "The file is larger than 10 MB.");
    public static readonly Error SectionNotAdded = Error.Conflict("iep.sections.not_added", "No Supervisor added this section by hand.");
    public static readonly Error SectionInSettings =
        Error.Conflict("iep.sections.in_settings", "The settings of the IEP show this section. Change it there.");
    public static readonly Error SectionNotEmpty = Error.Conflict("iep.sections.not_empty", "Something was written in this section, so it stays.");
    public static readonly Error BehaviourNotFound = Error.NotFound("iep.behaviour_plan.not_found", "The behaviour plan has no such entry.");
    public static readonly Error BehaviourStrategyNotOffered =
        Error.BadRequest("iep.behaviour_plan.strategy_not_offered", "One of these is not an active teaching strategy.");
    public static readonly Error BehaviourResponsibleNotOnCareTeam = Error.BadRequest(
        "iep.behaviour_plan.responsible_not_on_care_team", "The responsible person is not a care team member who works in the student's branch.");
    public static readonly Error BehaviourObjectiveNotQuantity =
        Error.BadRequest("iep.behaviour_plan.objective_not_quantity", "Only a Quantity objective measures a behaviour.");

    /// <summary>It names no session and no result: the caller can be somebody who does not read them.</summary>
    public static readonly Error ObjectiveMeasureInUse = Error.Conflict(
        "iep.objectives.measure_in_use", "Sessions go by the measurement type and the unit of this objective, so both stay. Stop it and add it again.");

    /// <summary>The entry has to let go of it first.</summary>
    public static readonly Error ObjectiveMeasuresBehaviour = Error.Conflict(
        "iep.objectives.measures_behaviour", "The behaviour plan is linked to this objective, so it stays a Quantity objective.");
    public static readonly Error TransitionNotFound = Error.NotFound("iep.transition_plan.not_found", "The IEP has no transition plan.");
    public static readonly Error TransitionActionNotFound = Error.NotFound("iep.transition_plan.action_not_found", "The transition plan has no such action.");
    public static readonly Error TransitionResponsibleNotStaff = Error.BadRequest(
        "iep.transition_plan.responsible_not_staff", "The responsible person is not on the staff of the student's branch.");
    public static readonly Error FamilyPracticeNotFound = Error.NotFound("iep.family_role.not_found", "The family role has no such objective to practise.");
    public static readonly Error FamilyPracticeAlreadyAdded = Error.Conflict("iep.family_role.already_added", "The family practises this objective already.");
    public static readonly Error FamilyPracticePending =
        Error.Conflict("iep.family_role.objective_pending", "A Pending objective is not practised at home before it is approved.");

    /// <summary>Also without a photo, and for whoever is not given the marks.</summary>
    public static readonly Error DoneMarkPhotoNotFound = Error.NotFound("iep.family_role.photo_not_found", "The family role has no such photo.");
    public static readonly Error ConsultationNotFound = Error.NotFound("iep.consultation.not_found", "The IEP has no such consultation.");
    public static readonly Error ConsultationOnActiveOnly =
        Error.Conflict("iep.consultation.active_only", "A consultation is logged on an Active IEP only.");
    public static readonly Error ConsultationCareTeamOnly =
        Error.Forbidden("iep.consultation.care_team_only", "Only a care team member or a Supervisor adds a consultation.");
    public static readonly Error ConsultationNotYours =
        Error.Forbidden("iep.consultation.not_yours", "Only a Supervisor or who added it corrects a consultation.");
    public static readonly Error ConsultationInFuture = Error.BadRequest("iep.consultation.in_future", "The day of a consultation is not after today.");
    public static readonly Error ActivateOnDraftOnly = Error.Conflict("iep.activation.draft_only", "Only a Draft IEP is activated.");

    /// <summary>The rule is that of <see cref="StudentLeft"/>.</summary>
    public static readonly Error ActivationStudentLeft = Error.Conflict(
        "iep.activation.student_left", "The student is neither an applicant nor enrolled, so the IEP is not activated.");
    public static readonly Error GuardianViewNeedsActivation = Error.Conflict(
        "iep.guardian_view.active_only", "What the guardian sees is confirmed with the activation. An IEP that was never activated shows them nothing.");
    public static readonly Error ShowCancelledOnly = Error.Conflict(
        "iep.guardian_view.cancelled_only", "Only a Cancelled IEP is shown to the guardian or hidden from them as a whole.");
    public static readonly Error GuardianTermNotFound = Error.NotFound("iep.guardian_terms.not_found", "There is no such term to look back at.");
    public static readonly Error MeetingNotFound = Error.NotFound("iep.team_meeting.not_found", "No team meeting is recorded on the IEP.");
    public static readonly Error MeetingInFuture = Error.BadRequest("iep.team_meeting.in_future", "The day of a team meeting is not after today.");
    public static readonly Error MeetingCopyNotFound = Error.NotFound("iep.team_meeting.copy_not_found", "The IEP has no such signed copy.");
    public static readonly Error MeetingCopyFileType = Error.BadRequest("iep.team_meeting.file_type", "The file must be a PDF, JPEG or PNG.");
    public static readonly Error MeetingCopyTooLarge = Error.BadRequest("iep.team_meeting.file_too_large", "The file is larger than 10 MB.");
    public static readonly Error ReviewNotFound = Error.NotFound("iep.reviews.not_found", "The IEP has no such review.");
    public static readonly Error ReviewOnActiveOnly = Error.Conflict("iep.reviews.active_only", "Only an Active IEP is reviewed.");
    public static readonly Error ReviewInFuture = Error.BadRequest("iep.reviews.in_future", "The day of a review is not after today.");
    public static readonly Error ReviewViewCareTeamOnly =
        Error.Forbidden("iep.reviews.care_team_only", "Only a care team member adds a view to a review.");
    public static readonly Error ReviewFileNotFound = Error.NotFound("iep.reviews.file_not_found", "The IEP has no such file of a review.");
    public static readonly Error ReviewFileType = Error.BadRequest("iep.reviews.file_type", "The file must be a PDF, JPEG or PNG.");
    public static readonly Error ReviewFileTooLarge = Error.BadRequest("iep.reviews.file_too_large", "The file is larger than 10 MB.");
    public static readonly Error EndDateOnActiveOnly = Error.Conflict(
        "iep.end_date.active_only", "The activation sets the end date. After that it is changed on the Active IEP.");

    /// <summary>The IEP would be Completed at once, whatever waits.</summary>
    public static readonly Error GracePeriodOver = Error.BadRequest(
        "iep.grace_period.over", "With so few days the grace period would be over already. Complete the IEP instead.");
    public static readonly Error CompleteOnActiveOnly = Error.Conflict("iep.completion.active_only", "Only an Active IEP is completed. A Draft is cancelled.");
    public static readonly Error NoEligibleDiagnosis = Error.Conflict(
        "iep.new_draft.no_eligible_diagnosis", "The last approved diagnosis of the student does not say Eligible, or there is none.");
    public static readonly Error DiagnosisInUse = Error.Conflict(
        "iep.new_draft.diagnosis_in_use", "The last approved diagnosis of the student gave an IEP that was not cancelled.");
    public static readonly Error StudentLeft = Error.Conflict("iep.new_draft.student_left", "The student is neither an applicant nor enrolled.");
    public static readonly Error PrepareFromActiveOnly = Error.Conflict("iep.next_iep.active_only", "The next IEP is prepared from the Active one.");
    public static readonly Error CarryOverOnDraftOnly = Error.Conflict(
        "iep.carry_over.draft_only", "The objectives that go on are chosen while the next IEP is a Draft.");

    /// <summary>After a re-diagnosis its weak points give the objectives.</summary>
    public static readonly Error NothingToCarryOver = Error.Conflict(
        "iep.carry_over.not_prepared", "The Draft was not prepared from another IEP, so there are no objectives to take over.");
    public static readonly Error MasteredNotCarriedOver = Error.Conflict("iep.carry_over.mastered", "A Mastered objective does not go on.");
    public static readonly Error PendingNotCarriedOver = Error.Conflict(
        "iep.carry_over.pending", "A Pending objective does not go on. A Supervisor approves it first, or it is written again.");
    public static readonly Error ReplacedNotCarriedOver = Error.Conflict(
        "iep.carry_over.replaced", "The earlier IEP has this objective again since it was stopped. Only the later one can go on.");
    public static readonly Error ReopenEndedOnly = Error.Conflict("iep.reopening.ended_only", "Only a Completed or a Cancelled IEP is reopened.");

    /// <summary>It would become Active without the checks of an activation.</summary>
    public static readonly Error ReopenNeverActive = Error.Conflict(
        "iep.reopening.never_active", "The IEP was cancelled as a Draft and never was Active. Make a new Draft instead.");

    /// <summary>What was ever Active stays, and can only be cancelled.</summary>
    public static readonly Error DeleteDraftOnly = Error.Conflict("iep.deletion.draft_only", "Only a Draft IEP is deleted. An Active one is cancelled.");
    public static readonly Error ScheduleWeekOver = Error.Conflict(
        "iep.class_schedule.week_over", "The week is over, so its Class Schedule no longer changes.");
    public static readonly Error ScheduleAlreadyApproved = Error.Conflict(
        "iep.class_schedule.already_approved", "The Class Schedule of this week is approved already. It is changed directly.");
    public static readonly Error ScheduleSessionNotFound = Error.NotFound("iep.class_schedule.session_not_found", "The week has no such session.");
    public static readonly Error ScheduleStudentNotFound = Error.NotFound(
        "iep.class_schedule.student_not_found", "The student was not found in this branch.");

    /// <summary>To another week it goes from the IEP.</summary>
    public static readonly Error ScheduleDayInAnotherWeek = Error.BadRequest(
        "iep.class_schedule.day_in_another_week", "Here a session only gets another day of the same week.");
    public static readonly Error ScheduleNothingLeft = Error.Conflict(
        "iep.class_schedule.nothing_left", "Each Planned session of the service has a day or a place already.");

    /// <summary>For copying and filling, which plan a whole week at once.</summary>
    public static readonly Error ScheduleNotEmpty = Error.Conflict(
        "iep.class_schedule.not_empty", "Sessions stand in this week already, or it is approved. Place the others one at a time.");
    public static readonly Error ScheduleNothingToCopy = Error.Conflict(
        "iep.class_schedule.nothing_to_copy", "The week before has no session of a service that still has one to place in this week.");
    public static readonly Error ScheduleCanCopy = Error.Conflict(
        "iep.class_schedule.can_copy", "The week before can be copied, so this one is not filled with suggested days.");

    /// <summary>Somebody placed, moved or removed one meanwhile.</summary>
    public static readonly Error ScheduleOrderOutdated = Error.Conflict(
        "iep.class_schedule.order_outdated", "The day has other sessions by now. Read it again.");
    public static readonly Error GroupServiceNotGroup = Error.BadRequest(
        "iep.session_groups.not_a_group_service", "Only sessions of a service that is marked as group can be in a group.");
    public static readonly Error GroupAnotherTeacher = Error.BadRequest("iep.session_groups.another_teacher", "The sessions of a group have the same teacher.");
    public static readonly Error GroupAnotherDay = Error.BadRequest("iep.session_groups.another_day", "The sessions of a group are on the same day.");
    public static readonly Error GroupSameStudent = Error.BadRequest(
        "iep.session_groups.same_student", "The group has a session of this student already. Each session of a group is of another student.");

    /// <summary>One of the two is in force and the other one only in the draft.</summary>
    public static readonly Error GroupApproveFirst = Error.Conflict(
        "iep.session_groups.approve_first", "One of the sessions counts already, and the other one only once the week is approved. Approve the week first.");
    public static readonly Error GroupNotFound = Error.NotFound("iep.session_groups.not_found", "The group of sessions was not found.");
    public static readonly Error RoomNotFound = Error.NotFound("iep.rooms.not_found", "The room was not found in this branch.");
    public static readonly Error RoomNameTaken = Error.Conflict("iep.rooms.name_taken", "Another active room of this branch has this name.");
    public static readonly Error AbsenceOverlap = Error.Conflict("iep.absences.overlap", "The person is already marked absent on one or more of these days.");
    public static readonly Error AbsenceNotFound = Error.NotFound("iep.absences.not_found", "The absence was not found in this branch.");
    public static readonly Error NotTeacher = Error.BadRequest("iep.absences.not_teacher", "The user is neither a teacher nor a specialist in this branch.");

    /// <summary>Names the Room that holds the name, so it can be activated instead of adding another.</summary>
    public static Error RoomNameTakenInactive(Guid roomId, string roomName) =>
        Error.Conflict("iep.rooms.name_taken_inactive", "A deactivated room of this branch has this name.")
            .WithExtension("roomId", roomId).WithExtension("roomName", roomName);

    /// <summary>Names everything that is missing, and not only the first thing.</summary>
    public static Error ActivationIncomplete(IReadOnlyList<string> missing) =>
        Error.Conflict("iep.activation.incomplete", $"The IEP cannot be activated yet. Missing: {string.Join(", ", missing)}.").WithExtension("missing", missing);

    /// <summary>A student never has two Active IEPs. An activation can name this one, which is then completed with it.</summary>
    public static Error AnotherIsActive(Guid activeIepId) =>
        Error.Conflict("iep.activation.another_active", "The student has an Active IEP.").WithExtension("activeIepId", activeIepId);

    /// <param name="keeps">What the Draft has that is not deleted, by name.</param>
    public static Error DraftKept(IReadOnlyList<string> keeps) =>
        Error.Conflict("iep.deletion.in_use", $"The Draft cannot be deleted. It has: {string.Join(", ", keeps)}. Cancel it instead.").WithExtension("keeps", keeps);

    /// <summary>Names each thing, so that somebody can decide on it.</summary>
    public static Error CompletionWaiting(IReadOnlyList<object> waiting) =>
        Error.Conflict("iep.completion.waiting", "The IEP is not completed while something on it waits for a Supervisor.").WithExtension("waiting", waiting);

    /// <summary>Names each one. The Supervisor waits for them, or ends the IEP anyway.</summary>
    public static Error CompletionUnfinished(IReadOnlyList<object> sessions) =>
        Error.Conflict("iep.completion.unfinished_sessions", $"{sessions.Count} sessions are not Complete. Confirm that they stay unfinished.")
            .WithExtension("unfinished", sessions);

    /// <param name="earliest">Today. When the date moves to an earlier day, a later day on which a session is recorded.</param>
    public static Error EndDateTooEarly(DateOnly earliest) =>
        Error.BadRequest("iep.end_date.too_early", $"The end date moves to {earliest:yyyy-MM-dd} at the earliest.").WithExtension("earliest", earliest);

    /// <param name="sessions">How many have a day that no longer holds then. None is removed.</param>
    public static Error EndDateMovesEarlier(int sessions) =>
        Error.Conflict("iep.end_date.moves_earlier", $"The IEP would end earlier, and {sessions} more sessions would need rescheduling. Confirm this number first.")
            .WithExtension("count", sessions);

    /// <param name="days">Of the sessions that would go, in order: one for each session, so a day can be there twice.</param>
    public static Error SessionsWithDayToRemove(IReadOnlyList<DateOnly> days) =>
        Error.Conflict("iep.sessions.removes_days", $"This removes {days.Count} sessions that have a day. Confirm these days first.")
            .WithExtension("count", days.Count).WithExtension("days", days);

    /// <param name="recorded">How many sessions of the service are no longer Planned.</param>
    public static Error TotalBelowRecorded(int recorded) =>
        Error.Conflict("iep.sessions.total_below_recorded", $"{recorded} sessions of the service are recorded, or their day has come and they were in a group. These stay.").WithExtension("recorded", recorded);

    /// <param name="lastDay">The last one that a session of the IEP can have.</param>
    public static Error SessionDayAfterEnd(DateOnly lastDay) =>
        Error.BadRequest("iep.sessions.day_after_end", "The IEP and its grace period are over by this day.").WithExtension("lastDay", lastDay);

    /// <param name="firstDay">The first day that a report of the IEP can have.</param>
    /// <param name="lastDay">The last one.</param>
    public static Error ReportPeriodOutside(DateOnly firstDay, DateOnly lastDay) =>
        Error.BadRequest("iep.reports.period_outside", "The period is not within the days that the IEP has had so far.")
            .WithExtension("firstDay", firstDay).WithExtension("lastDay", lastDay);

    /// <summary>One Draft at a time follows a report.</summary>
    public static Error ReportNewVersionExists(Guid draftId) =>
        Error.Conflict("iep.reports.new_version_exists", "There is a Draft of the next version already.").WithExtension("draftId", draftId);

    /// <param name="startDate">Of the IEP: the first day that it can be.</param>
    public static Error SessionHeldBeforeStart(DateOnly startDate) =>
        Error.BadRequest("iep.sessions.held_before_start", "The IEP was not Active yet on the held date.").WithExtension("startDate", startDate);

    /// <summary>Names everything that is missing, and not only the first thing.</summary>
    /// <param name="form">With the questions and the files that are among them; null when only the record is asked.</param>
    public static Error SessionMissing(IReadOnlyList<SessionGap> missing, AskedOfSession? form = null) =>
        Error.Conflict("iep.sessions.missing", $"The session is not Complete yet. Missing: {string.Join(", ", missing)}.")
            .WithExtension("missing", missing.Select(m => m.ToString()).ToArray())
            .WithExtension("questions", (form ?? AskedOfSession.Empty).MissingQuestions.Select(q => new { q.Id, Text = new { Ar = q.TextAr, En = q.TextEn } }).ToArray())
            .WithExtension("files", (form ?? AskedOfSession.Empty).MissingFiles.Select(f => f.ToString()).ToArray());

    /// <summary>Why a session does not start while another one runs.</summary>
    public static Error SessionBusy(BusyPart part) => part switch
    {
        BusyPart.Student => Error.Conflict("iep.sessions.student_busy", "The student is in another running session. That one is saved first."),
        BusyPart.Teacher => Error.Conflict("iep.sessions.teacher_busy", "Who holds the session is in another running session. That one is saved first."),
        _ => Error.Conflict("iep.sessions.room_busy", "The room is in use by another running session. That one is saved first."),
    };

    /// <summary>Each of these names the objective, because a record has the results of many.</summary>
    public static Error ResultRefused(ResultRefusal refusal, Guid objectiveId)
    {
        Error error = refusal switch
        {
            ResultRefusal.NotYours => Error.Forbidden(
                "iep.session_results.not_yours", "Only who is responsible for the objective or a Supervisor records a result of it."),
            ResultRefusal.Pending => Error.Conflict("iep.session_results.pending", "A Pending objective gets no result before it is approved."),
            ResultRefusal.Mastered => Error.Conflict("iep.session_results.mastered", "A Mastered objective gets no more results."),
            ResultRefusal.BeforeCheck => Error.Conflict(
                "iep.session_results.before_check", "The session was held before the day of the follow-up check of the objective."),
            ResultRefusal.Stopped => Error.Conflict("iep.session_results.stopped", "A Stopped objective gets no more results."),
            _ => Error.Conflict("iep.session_results.no_responsible", "The objective gets a result once somebody is responsible for it."),
        };
        return error.WithExtension("objectiveId", objectiveId);
    }

    public static Error ResultWrongMeasure(Guid objectiveId) =>
        Error.BadRequest("iep.session_results.wrong_measure", "The result does not fit how the objective is measured.").WithExtension("objectiveId", objectiveId);

    public static Error ResultHelpOnRating(Guid objectiveId) =>
        Error.BadRequest("iep.session_results.help_on_rating", "The score of a Rating objective says the help already.").WithExtension("objectiveId", objectiveId);

    public static Error SessionDayOff(string nameAr, string nameEn) =>
        Error.BadRequest("iep.sessions.day_off", $"The branch has a day off: {nameEn}.")
            .WithExtension("dayOffNameAr", nameAr).WithExtension("dayOffNameEn", nameEn);

    /// <summary>Names the Room: from the IEP nobody chose it, the session has it already.</summary>
    public static Error SessionRoomFull(Guid roomId, string roomName) =>
        Error.BadRequest("iep.sessions.room_full", $"With this session the day of the room {roomName} is longer than the school day.")
            .WithExtension("roomId", roomId).WithExtension("roomName", roomName);

    /// <summary>It was deactivated, or it is one of another branch.</summary>
    public static Error SessionRoomNotOffered(Guid roomId) =>
        Error.BadRequest("iep.sessions.room_not_offered", "This is not an active room of the branch.").WithExtension("roomId", roomId);

    /// <param name="problems">Each place that does not hold any more, with its code.</param>
    public static Error ScheduleHasProblems(IReadOnlyList<object> problems) =>
        Error.Conflict("iep.class_schedule.has_problems", $"{problems.Count} sessions cannot stand where they are planned. Move them or take them out first.")
            .WithExtension("problems", problems);

    /// <param name="goalIds">The goals that the review needs a decision for.</param>
    public static Error ReviewDecisionPerGoal(IReadOnlyList<Guid> goalIds) =>
        Error.BadRequest("iep.reviews.decision_per_goal", "The review needs one decision for each of its goals, and none for another.")
            .WithExtension("goalIds", goalIds);

    /// <summary>A student never has two Draft IEPs.</summary>
    public static Error DraftExists(Guid draftIepId) =>
        Error.Conflict("iep.new_draft.draft_exists", "The student has a Draft IEP.").WithExtension("draftIepId", draftIepId);

    /// <param name="parts">Those of the request that no guardian is ever shown.</param>
    public static Error NeverShownToGuardian(IReadOnlyList<string> parts) =>
        Error.BadRequest("iep.guardian_view.never_shown", $"A guardian is never shown this: {string.Join(", ", parts)}.").WithExtension("parts", parts);
}
