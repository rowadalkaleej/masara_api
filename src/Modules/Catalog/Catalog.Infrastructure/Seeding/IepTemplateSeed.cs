using System.Text.Json.Nodes;
using BuildingBlocks.Definitions;
using C = Catalog.Contracts.CatalogDefinitions;

namespace Catalog.Infrastructure.Seeding;

/// <summary>The standard template, so that an IEP can start before the school builds its own.</summary>
internal static class IepTemplateSeed
{
    public static SeedDefinition Standard { get; } =
        new(C.IepTemplate, C.StandardTemplateCode, "قالب الخطة القياسي", "Standard template")
        {
            Attributes = new JsonObject
            {
                ["length"] = "EndOfAcademicYear",
                ["noticeDays"] = 14,
                ["graceDays"] = 7,
                ["behaviourPlan"] = "Hidden",
                ["transitionPlan"] = "Hidden",
                ["familyRole"] = "Hidden",
                ["consultation"] = "Hidden",
                ["sessionsWithoutImprovement"] = 4,
                ["daysWithoutSession"] = 21,
                ["followUpCheckDays"] = 28,
                ["masteryRule"] = new JsonObject { ["sessions"] = 3, ["consecutive"] = true },
                // Not the student's own views: a student can say something that is not for the family.
                ["guardianSees"] = new JsonArray(
                    "GoalsAndObjectives", "Services", "Accommodations", "Progress", "Placement", "SupportServices", "TransitionPlan", "FamilyRole",
                    "PresentLevel", "FamilyPriorities"),
            },
        };
}
