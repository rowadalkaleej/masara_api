using BuildingBlocks.Definitions;
using Iep.Domain.Ieps;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Iep.Infrastructure.Persistence;

internal sealed class IepBehaviourConfiguration : IEntityTypeConfiguration<IepBehaviour>
{
    public void Configure(EntityTypeBuilder<IepBehaviour> b)
    {
        b.ToTable("iep_behaviours");
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Ignore(e => e.Name);
        b.Property(e => e.Behaviour).HasMaxLength(IepBehaviour.TextMaxLength);
        b.Property(e => e.Reason).HasConversion<string>().HasMaxLength(20);
        b.Property(e => e.Replacement).HasMaxLength(IepBehaviour.TextMaxLength);
        b.Property(e => e.WhatToDo).HasMaxLength(IepBehaviour.TextMaxLength);
        b.HasMany(e => e.Strategies).WithOne().HasForeignKey(s => s.IepBehaviourId);
        b.HasOne<IepObjective>().WithMany().HasForeignKey(e => e.ObjectiveId).OnDelete(DeleteBehavior.NoAction);
    }
}

internal sealed class IepBehaviourStrategyConfiguration : IEntityTypeConfiguration<IepBehaviourStrategy>
{
    public void Configure(EntityTypeBuilder<IepBehaviourStrategy> b)
    {
        b.ToTable("iep_behaviour_strategies");
        b.HasKey(s => s.Id);
        b.Property(s => s.Id).ValueGeneratedNever();
        b.Ignore(s => s.Strategy);
        b.Property(s => s.StrategyCode).HasMaxLength(ReferenceDefinition.CodeMaxLength);
        b.Property(s => s.StrategyNameAr).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.Property(s => s.StrategyNameEn).HasMaxLength(ReferenceDefinition.NameMaxLength);
        b.HasOne<IndividualPlan>().WithMany().HasForeignKey(s => s.IepId);
        b.HasIndex(s => new { s.IepBehaviourId, s.StrategyId }).IsUnique();
        b.HasIndex(s => s.StrategyId);
    }
}

internal sealed class IepTransitionConfiguration : IEntityTypeConfiguration<IepTransition>
{
    public void Configure(EntityTypeBuilder<IepTransition> b)
    {
        // The key is the IEP, which has one transition plan at most.
        b.ToTable("iep_transitions");
        b.HasKey(t => t.IepId);
        b.Property(t => t.IepId).ValueGeneratedNever();
        b.Property(t => t.Type).HasConversion<string>().HasMaxLength(20);
        b.HasMany(t => t.Actions).WithOne().HasForeignKey(a => a.IepId);
    }
}

internal sealed class IepTransitionActionConfiguration : IEntityTypeConfiguration<IepTransitionAction>
{
    public void Configure(EntityTypeBuilder<IepTransitionAction> b)
    {
        b.ToTable("iep_transition_actions", t => t.HasCheckConstraint("ck_iep_transition_actions_done", "(\"DoneAt\" IS NULL) = (\"DoneBy\" IS NULL)"));
        b.HasKey(a => a.Id);
        b.Property(a => a.Id).ValueGeneratedNever();
        b.Ignore(a => a.Name);
        b.Property(a => a.Description).HasMaxLength(IepTransitionAction.DescriptionMaxLength);
    }
}

internal sealed class IepFamilyPracticeConfiguration : IEntityTypeConfiguration<IepFamilyPractice>
{
    public void Configure(EntityTypeBuilder<IepFamilyPractice> b)
    {
        b.ToTable("iep_family_practices");
        b.HasKey(p => p.Id);
        b.Property(p => p.Id).ValueGeneratedNever();
        b.Ignore(p => p.Instruction);
        b.HasOne<IepObjective>().WithMany().HasForeignKey(p => p.ObjectiveId).OnDelete(DeleteBehavior.NoAction);

        // The family practises an objective once.
        b.HasIndex(p => p.ObjectiveId).IsUnique();
    }
}

internal sealed class IepConsultationConfiguration : IEntityTypeConfiguration<IepConsultation>
{
    public void Configure(EntityTypeBuilder<IepConsultation> b)
    {
        b.ToTable("iep_consultations");
        b.HasKey(c => c.Id);
        b.Property(c => c.Id).ValueGeneratedNever();
        b.Ignore(c => c.Name);
        b.Ignore(c => c.Values);
        b.Property(c => c.Participants).HasMaxLength(IepConsultation.ParticipantsMaxLength);
        b.Property(c => c.Topic).HasMaxLength(IepConsultation.TopicMaxLength);
    }
}
