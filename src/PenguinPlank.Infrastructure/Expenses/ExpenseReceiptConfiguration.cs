using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Expenses;

namespace PenguinPlank.Infrastructure.Expenses;

internal sealed class ExpenseReceiptConfiguration : IEntityTypeConfiguration<ExpenseReceipt>
{
    public void Configure(EntityTypeBuilder<ExpenseReceipt> builder)
    {
        builder.ToTable("ExpenseReceipts");
        builder.Property(receipt => receipt.ContentType).HasMaxLength(32).IsRequired();
        builder.Property(receipt => receipt.Content).IsRequired();
        builder.HasOne<BusinessExpense>().WithMany().HasForeignKey(receipt => receipt.ExpenseId).IsRequired();
        builder.HasIndex(receipt => receipt.ExpenseId);
    }
}
