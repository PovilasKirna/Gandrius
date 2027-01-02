using Gandrius.Application.Recordings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Gandrius.Infrastructure.Recordings;

/// <summary>
/// The recordings, and which one each text plays. The migrations add what a model can't say: a recording can only be added,
/// and only one list of orders can be without an end.
/// </summary>
internal sealed class RecordingTables
    : IEntityTypeConfiguration<StoredRecording>,
        IEntityTypeConfiguration<SpokenRow>,
        IEntityTypeConfiguration<SpokenByVoiceRow>,
        IEntityTypeConfiguration<StoredOrder>,
        IEntityTypeConfiguration<StoredOrderList>,
        IEntityTypeConfiguration<StoredOrderListLine>
{
    private const string Schema = "course";

    public void Configure(EntityTypeBuilder<StoredRecording> builder)
    {
        builder.ToTable("recordings", Schema);
        builder.HasKey(recording => recording.Hash);
        builder.Property(recording => recording.Voice).HasConversion<string>();
        builder.Property(recording => recording.Way).HasConversion<string>();
        builder.Property(recording => recording.MadeFrom).HasMaxLength(AddRecording.MaxLetters);
    }

    public void Configure(EntityTypeBuilder<SpokenRow> builder)
    {
        builder.ToTable("spoken", Schema);
        builder.HasKey(spoken => spoken.Text);

        // With the text in it, no text can play the recording of another one.
        builder.HasOne<StoredRecording>().WithMany()
            .HasForeignKey(spoken => new { spoken.Text, spoken.Hash })
            .HasPrincipalKey(recording => new { recording.Text, recording.Hash })
            .OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<SpokenByVoiceRow> builder)
    {
        builder.ToTable("spoken_by_voice", Schema);
        builder.HasKey(spoken => new { spoken.Text, spoken.Voice });
        builder.Property(spoken => spoken.Voice).HasConversion<string>();

        // With the voice in it too, nobody can speak with the voice of someone else.
        builder.HasOne<StoredRecording>().WithMany()
            .HasForeignKey(spoken => new { spoken.Text, spoken.Voice, spoken.Hash })
            .HasPrincipalKey(recording => new { recording.Text, recording.Voice, recording.Hash })
            .OnDelete(DeleteBehavior.Restrict);
    }

    public void Configure(EntityTypeBuilder<StoredOrder> builder)
    {
        builder.ToTable("recording_orders", Schema);
        builder.Property(order => order.Id).ValueGeneratedNever();
        builder.Property(order => order.Voice).HasConversion<string>();
        builder.Property(order => order.Way).HasConversion<string>();
        builder.Property(order => order.Problem).HasConversion<string>();
        builder.Property(order => order.Reads).HasMaxLength(RecordingOrder.MaxLength);
        builder.HasOne<StoredRecording>().WithMany().HasForeignKey(order => order.Hash).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(order => order.At);
    }

    public void Configure(EntityTypeBuilder<StoredOrderList> builder)
    {
        builder.ToTable("recording_lists", Schema);
        builder.Property(list => list.Id).ValueGeneratedNever();
        builder.Property(list => list.EndedBecause).HasConversion<string>();
    }

    public void Configure(EntityTypeBuilder<StoredOrderListLine> builder)
    {
        builder.ToTable("recording_list_lines", Schema);
        builder.HasKey(line => new { line.ListId, line.Number });
        builder.Property(line => line.Voice).HasConversion<string>();
        builder.Property(line => line.Way).HasConversion<string>();
        builder.Property(line => line.Reads).HasMaxLength(RecordingOrder.MaxLength);
        builder.Property(line => line.Meaning).HasMaxLength(RecordingOrder.MaxLength);
        builder.HasOne<StoredOrderList>().WithMany().HasForeignKey(line => line.ListId).OnDelete(DeleteBehavior.Restrict);

        // The order itself comes later, so this can't lead to its table.
        builder.HasIndex(line => line.OrderId).IsUnique();
    }
}
