using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PenguinPlank.Domain.Expenses;

namespace PenguinPlank.Infrastructure.Expenses;

internal sealed class BusinessExpenseConfiguration : IEntityTypeConfiguration<BusinessExpense>
{
    public void Configure(EntityTypeBuilder<BusinessExpense> builder)
    {
        builder.ToTable("BusinessExpenses", table =>
        {
            table.HasCheckConstraint("CK_BusinessExpenses_Amount", "[Amount] > 0");
            table.HasCheckConstraint("CK_BusinessExpenses_DeductiblePercent", "[DeductiblePercent] IS NULL OR ([DeductiblePercent] >= 0 AND [DeductiblePercent] <= 100)");
        });
        builder.Property(expense => expense.Category).HasMaxLength(64).IsRequired();
        builder.Property(expense => expense.Vendor).HasMaxLength(200).IsRequired();
        builder.Property(expense => expense.Description).HasMaxLength(500).IsRequired();
        builder.Property(expense => expense.Currency).HasMaxLength(3).IsRequired();
        builder.Property(expense => expense.Amount).HasPrecision(17, 2);
        builder.Property(expense => expense.DeductiblePercent).HasPrecision(5, 2);
        builder.HasIndex(expense => expense.Date);
    }
}
