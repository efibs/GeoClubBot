using Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Infrastructure.OutputAdapters.DataAccess.Configurations;

public class AiQuizItemEntityConfiguration : IEntityTypeConfiguration<AiQuizItem>
{
    public void Configure(EntityTypeBuilder<AiQuizItem> builder)
    {
        builder.HasKey(x => x.ChunkId);
        builder.Property(x => x.ChunkId).ValueGeneratedNever();

        builder.Property(x => x.Version).IsRequired();
        builder.Property(x => x.ContentHash).IsRequired().HasMaxLength(64);
        builder.Property(x => x.Country).HasMaxLength(128);
        builder.Property(x => x.SourceType).HasMaxLength(64);
        builder.Property(x => x.ModelId).HasMaxLength(256);
        builder.Property(x => x.RatedAtUtc).IsRequired();
        builder.Property(x => x.PictureText).HasMaxLength(AiQuizItem.MaxPictureTextLength);
        builder.PrimitiveCollection(x => x.Withheld).IsRequired();
        builder.Property(x => x.Topic).HasConversion<string>().HasMaxLength(32);

        builder.HasMany(x => x.Questions)
            .WithOne()
            .HasForeignKey(x => x.ChunkId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Ignore(x => x.DomainEvents);

        // What a quiz filters by: a country's pictures of the current generation.
        builder.HasIndex(x => new { x.Version, x.Country });
    }
}

public class AiQuizItemQuestionEntityConfiguration : IEntityTypeConfiguration<AiQuizItemQuestion>
{
    public void Configure(EntityTypeBuilder<AiQuizItemQuestion> builder)
    {
        builder.HasKey(x => new { x.ChunkId, x.Kind });

        // Stored as text so the value is readable in the database and survives an enum reordering.
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
        builder.Property(x => x.Difficulty).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(x => x.RatedDifficulty).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(x => x.Answer).IsRequired().HasMaxLength(128);
        builder.PrimitiveCollection(x => x.Decoys).IsRequired();
        builder.Property(x => x.HowToTell).HasMaxLength(AiQuizItemQuestion.MaxHowToTellLength);
        builder.PrimitiveCollection(x => x.DecoyNotes).IsRequired();

        builder.UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(x => new { x.Kind, x.Difficulty });
    }
}

public class AiQuizRoundEntityConfiguration : IEntityTypeConfiguration<AiQuizRound>
{
    public void Configure(EntityTypeBuilder<AiQuizRound> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();

        builder.Property(x => x.ChunkId).IsRequired();
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(x => x.Difficulty).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(x => x.AskedDifficulty).HasConversion<string>().HasMaxLength(16);
        builder.PrimitiveCollection(x => x.Options).IsRequired();
        builder.Property(x => x.CorrectIndex).IsRequired();
        builder.Property(x => x.CountryName).HasMaxLength(128);
        builder.Property(x => x.Guide).IsRequired().HasMaxLength(512);
        builder.Property(x => x.Section).IsRequired().HasMaxLength(1024);
        builder.Property(x => x.Explanation).IsRequired().HasMaxLength(2048);
        builder.Property(x => x.HowToTell).HasMaxLength(AiQuizItemQuestion.MaxHowToTellLength);
        builder.PrimitiveCollection(x => x.OptionNotes).IsRequired();
        builder.Property(x => x.SourceUrl).IsRequired().HasMaxLength(2048);
        builder.Property(x => x.ImageUrl).IsRequired().HasMaxLength(2048);
        builder.Property(x => x.AskedCountry).HasMaxLength(100);
        builder.Property(x => x.AskedTopic).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.ChannelId).IsRequired();
        builder.Property(x => x.AskedByUserId).IsRequired();
        builder.Property(x => x.AskedAtUtc).IsRequired();
        builder.Property(x => x.RevealAtUtc).IsRequired();
        builder.Property(x => x.SpeedLowestPercent).IsRequired().HasDefaultValue(100).ValueGeneratedNever();

        builder.HasMany(x => x.Guesses)
            .WithOne()
            .HasForeignKey(x => x.RoundId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Ignore(x => x.IsRevealed);
        builder.Ignore(x => x.CorrectOption);
        builder.Ignore(x => x.RightGuesses);
        builder.Ignore(x => x.Speed);

        builder.UsePropertyAccessMode(PropertyAccessMode.Field);
        builder.Ignore(x => x.DomainEvents);

        // What the reveal job reads every minute, and what puts pictures asked long ago first.
        builder.HasIndex(x => new { x.RevealedAtUtc, x.RevealAtUtc });
        builder.HasIndex(x => x.ChunkId);

        // A series' questions (#576): queued ones are deleted with a stopped series by hand, the rest kept.
        builder.Property(x => x.SeriesPosition).IsRequired().HasDefaultValue(0).ValueGeneratedNever();
        builder.Property(x => x.SeriesSize).IsRequired().HasDefaultValue(0).ValueGeneratedNever();
        builder.Property(x => x.IsQueued).IsRequired().HasDefaultValue(false).ValueGeneratedNever();
        builder.HasOne<AiQuizSeries>()
            .WithMany()
            .HasForeignKey(x => x.SeriesId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(x => new { x.SeriesId, x.SeriesPosition });

        // One daily question a day (#577), whatever posts it.
        builder.HasIndex(x => x.DailyDate).IsUnique().HasFilter("\"DailyDate\" IS NOT NULL");

        // A practice question (#579) is its member's alone; the reveal job leaves it be.
        builder.HasIndex(x => x.PracticeUserId).HasFilter("\"PracticeUserId\" IS NOT NULL");
    }
}

public class AiQuizPracticeCardEntityConfiguration : IEntityTypeConfiguration<AiQuizPracticeCard>
{
    public void Configure(EntityTypeBuilder<AiQuizPracticeCard> builder)
    {
        builder.HasKey(x => new { x.UserId, x.ChunkId, x.Kind });
        builder.Property(x => x.Step).IsRequired();
        builder.Property(x => x.DueAtUtc).IsRequired();
        builder.Property(x => x.Country).HasMaxLength(100);
        builder.Ignore(x => x.IsLearnt);

        // What a member's practice reads: their questions due, longest due first.
        builder.HasIndex(x => new { x.UserId, x.LearntAtUtc, x.DueAtUtc });
    }
}

public class AiQuizSeriesEntityConfiguration : IEntityTypeConfiguration<AiQuizSeries>
{
    public void Configure(EntityTypeBuilder<AiQuizSeries> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.ChannelId).IsRequired();
        builder.Property(x => x.AskedByUserId).IsRequired();
        builder.Property(x => x.QuestionCount).IsRequired();
        builder.Property(x => x.QuestionSeconds).IsRequired();
        builder.Property(x => x.StartedAtUtc).IsRequired();
        builder.Ignore(x => x.IsRunning);
        builder.Ignore(x => x.DomainEvents);

        // What the series job reads every few seconds while one runs.
        builder.HasIndex(x => x.EndedAtUtc);
    }
}

public class AiQuizGuessEntityConfiguration : IEntityTypeConfiguration<AiQuizGuess>
{
    public void Configure(EntityTypeBuilder<AiQuizGuess> builder)
    {
        // One guess each, held by the key itself.
        builder.HasKey(x => new { x.RoundId, x.UserId });

        builder.Property(x => x.OptionIndex).IsRequired();
        builder.Property(x => x.Correct).IsRequired();
        builder.Property(x => x.Points).IsRequired();
        builder.Property(x => x.AnsweredAtUtc).IsRequired();
        builder.Property(x => x.Streak).IsRequired();
        builder.Property(x => x.BonusPoints).IsRequired();

        builder.UsePropertyAccessMode(PropertyAccessMode.Field);

        // What the leaderboard groups.
        builder.HasIndex(x => new { x.AnsweredAtUtc, x.UserId });

        // A member's latest guess, which carries their streak (#587).
        builder.HasIndex(x => new { x.UserId, x.AnsweredAtUtc });
    }
}

public class AiQuizReportEntityConfiguration : IEntityTypeConfiguration<AiQuizReport>
{
    public void Configure(EntityTypeBuilder<AiQuizReport> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(x => x.Reason).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.ReportedAtUtc).IsRequired();

        builder.UsePropertyAccessMode(PropertyAccessMode.Field);

        // A member reports a question once.
        builder.HasIndex(x => new { x.ChunkId, x.Kind, x.UserId }).IsUnique();
        builder.HasIndex(x => x.ReportedAtUtc);
    }
}

public class AiQuizRetiredQuestionEntityConfiguration : IEntityTypeConfiguration<AiQuizRetiredQuestion>
{
    public void Configure(EntityTypeBuilder<AiQuizRetiredQuestion> builder)
    {
        builder.HasKey(x => new { x.ChunkId, x.Kind });
        builder.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(x => x.Reason).HasConversion<string>().HasMaxLength(32);
        builder.Property(x => x.RetiredAtUtc).IsRequired();

        builder.UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
