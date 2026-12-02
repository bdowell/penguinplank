using System.Collections.Frozen;
using PenguinPlank.Application.Abstractions;

namespace PenguinPlank.Application.IdentityAdministration.Authorization;

/// <summary>
/// The single decision point for which Phase B response fields are reserved for the Owner (requirements 6.12, 9.14,
/// 12.14, 14.7, 15.2, 15.7).
/// </summary>
/// <remarks>
/// <para>
/// Every Phase B response is built from an explicit DTO allowlist. A field that only the Owner may see is declared
/// once in <see cref="OwnerOnlyResponseFields"/>, is nullable on its contract, and is populated through
/// <see cref="OwnerOnly{T}"/>, so a Staff response carries <see langword="null"/> and the serializer omits the
/// property. A contract that has no Owner-only field (production, reconciliation, packing list, dashboard, search)
/// carries no field matching <see cref="IsOwnerOnlyFieldName"/> at all, and the contract guard test enforces that.
/// </para>
/// <para>The policy is pure: it takes a role and values and reads no ambient state.</para>
/// </remarks>
public static class StaffFieldExclusionPolicy
{
    private static readonly string[] s_ownerOnlyWords =
    [
        "Cost",
        "Margin",
        "Profit",
        "Fee",
        "Expense",
        "Contribution",
    ];

    private static readonly FrozenSet<string> s_ownerOnlyResponseFields = new[]
    {
        "EventResponse.ApplicationFee",
        "EventResponse.BoothFee",
        "InventoryBalanceResponse.UnitCost",
        "InventoryBalanceResponse.TotalCost",
        "InventoryMovementLineResponse.CarriedCost",
        "SaleResponse.CostSnapshot",
        "SaleLineResponse.CostSnapshot",
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly FrozenSet<string> s_staffVisibleFeeFields = new[]
    {
        "SaleResponse.FeeTotal",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// Gets the response fields whose names match an Owner-only word but that are deliberately sent to Staff
    /// unchanged. <c>SaleResponse.FeeTotal</c> is the processing fee collected on a sale and is a required part of
    /// the sale totals; requirement 9.14 excludes only cost, margin, and profit from a Staff sale. Phase B always
    /// records it as zero. This is an open question for the Owner (should Staff see processing fees?), kept here so
    /// that any change is a visible edit to this list.
    /// </summary>
    public static IReadOnlySet<string> StaffVisibleFeeFields => s_staffVisibleFeeFields;

    /// <summary>
    /// Gets the Owner-only response fields as <c>TypeName.PropertyName</c>. Each is nullable and omitted from Staff
    /// JSON. Any other contract property whose name is an Owner-only field name is a violation.
    /// </summary>
    public static IReadOnlySet<string> OwnerOnlyResponseFields => s_ownerOnlyResponseFields;

    /// <summary>Determines whether the role may receive Owner-only fields.</summary>
    /// <param name="role">The authenticated actor's role.</param>
    /// <returns><see langword="true"/> for the Owner.</returns>
    public static bool CanViewOwnerFields(Role role) => role == Role.Owner;

    /// <summary>Returns the value for an Owner and <see langword="null"/> for any other role.</summary>
    /// <typeparam name="T">The value type of the Owner-only field.</typeparam>
    /// <param name="role">The authenticated actor's role.</param>
    /// <param name="value">The stored value.</param>
    /// <returns>The value for an Owner, otherwise <see langword="null"/>.</returns>
    public static T? OwnerOnly<T>(Role role, T? value)
        where T : struct => CanViewOwnerFields(role) ? value : null;

    /// <summary>
    /// Determines whether a property name denotes cost, margin, profit, fee, expense, or contribution data, by
    /// matching whole PascalCase words so that an unrelated name such as <c>Feed</c> is not flagged.
    /// </summary>
    /// <param name="propertyName">The contract property name.</param>
    /// <returns><see langword="true"/> when the name is an Owner-only field name.</returns>
    public static bool IsOwnerOnlyFieldName(string propertyName)
    {
        ArgumentException.ThrowIfNullOrEmpty(propertyName);

        foreach (string word in s_ownerOnlyWords)
        {
            int index = propertyName.IndexOf(word, StringComparison.Ordinal);
            while (index >= 0)
            {
                int end = index + word.Length;
                bool endsWord = end == propertyName.Length || !char.IsLower(propertyName[end]);
                if (endsWord)
                {
                    return true;
                }

                index = propertyName.IndexOf(word, end, StringComparison.Ordinal);
            }
        }

        return false;
    }
}
