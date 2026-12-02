using PenguinPlank.Application.Abstractions;
using PenguinPlank.Application.Common;
using PenguinPlank.Application.IdentityAdministration.Authorization;
using PenguinPlank.Application.Inventory;
using PenguinPlank.Contracts.Common;
using PenguinPlank.Contracts.Inventory;
using PenguinPlank.Domain.Inventory;

namespace PenguinPlank.Api.Endpoints;

/// <summary>
/// Maps the stock Contracts DTOs to and from the Application inventory requests and read models
/// through explicit field allowlists (requirements 2.7, 2.12, 15.1).
/// </summary>
/// <remarks>
/// Every response member is copied by name, so a field added to a read model never reaches a client
/// until it is added here on purpose. Cost fields are copied only for an Owner; for Staff the mapper
/// leaves them <see langword="null"/>, and the contracts omit null cost properties from the JSON, so a
/// Staff response has no cost member at all, whatever the reader returned. The mapper is pure and
/// performs no I/O (coding-standards Â§1).
/// </remarks>
public static class InventoryContractMapper
{
    /// <summary>Maps a receipt body to the Application request.</summary>
    /// <param name="contract">The request body.</param>
    /// <returns>The Application request.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="contract"/> is <see langword="null"/>.</exception>
    public static ReceiveStockRequest ToRequest(ReceiveStockContract contract)
    {
        System.ArgumentNullException.ThrowIfNull(contract);

        return new ReceiveStockRequest
        {
            LocationId = contract.LocationId,
            Lines = ToLines(contract.Lines),
            Reason = contract.Reason,
        };
    }

    /// <summary>Maps a transfer body to the Application request.</summary>
    /// <param name="contract">The request body.</param>
    /// <returns>The Application request.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="contract"/> is <see langword="null"/>.</exception>
    public static TransferStockRequest ToRequest(TransferStockContract contract)
    {
        System.ArgumentNullException.ThrowIfNull(contract);

        return new TransferStockRequest
        {
            SourceLocationId = contract.SourceLocationId,
            DestinationLocationId = contract.DestinationLocationId,
            Lines = ToLines(contract.Lines),
            Reason = contract.Reason,
        };
    }

    /// <summary>Maps an adjustment body to the Application request.</summary>
    /// <param name="contract">The request body.</param>
    /// <returns>The Application request.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="contract"/> is <see langword="null"/>.</exception>
    public static AdjustStockRequest ToRequest(AdjustStockContract contract)
    {
        System.ArgumentNullException.ThrowIfNull(contract);

        return new AdjustStockRequest
        {
            LocationId = contract.LocationId,
            VariantId = contract.VariantId,
            PieceId = contract.PieceId,
            SignedQuantity = contract.SignedQuantity,
            Reason = contract.Reason,
        };
    }

    /// <summary>
    /// Maps a damage or donation body to the Application request. The route decides the movement type, so a
    /// body that names the other type is rejected rather than silently overridden.
    /// </summary>
    /// <param name="contract">The request body.</param>
    /// <param name="routeMovementType">The type the route stands for: <see cref="MovementType.Damage"/> or <see cref="MovementType.Donation"/>.</param>
    /// <returns>The Application request.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="contract"/> is <see langword="null"/>.</exception>
    /// <exception cref="CatalogContractFormatException">Thrown when the body names a different movement type than the route.</exception>
    public static DamageOrDonationRequest ToRequest(DamageOrDonationContract contract, MovementType routeMovementType)
    {
        System.ArgumentNullException.ThrowIfNull(contract);

        if (!string.IsNullOrWhiteSpace(contract.MovementType)
            && !string.Equals(contract.MovementType.Trim(), routeMovementType.ToString(), System.StringComparison.OrdinalIgnoreCase))
        {
            throw new CatalogContractFormatException(
                $"The movement type '{contract.MovementType}' does not match this endpoint, which records '{routeMovementType}'.");
        }

        return new DamageOrDonationRequest
        {
            MovementType = routeMovementType,
            SourceLocationId = contract.SourceLocationId,
            Lines = ToLines(contract.Lines),
            Reason = contract.Reason,
        };
    }

    /// <summary>Maps a balance read model to its response, exposing cost only to an Owner.</summary>
    /// <param name="view">The balance read model.</param>
    /// <param name="role">The requesting actor's role.</param>
    /// <returns>The balance response.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="view"/> is <see langword="null"/>.</exception>
    public static InventoryBalanceResponse ToResponse(InventoryBalanceView view, Role role)
    {
        System.ArgumentNullException.ThrowIfNull(view);

        bool includeCost = StaffFieldExclusionPolicy.CanViewOwnerFields(role);
        return new InventoryBalanceResponse
        {
            BalanceId = view.BalanceId,
            VariantId = view.VariantId,
            LocationId = view.LocationId,
            Quantity = view.Quantity,
            UnitCost = includeCost ? view.UnitCost : null,
            TotalCost = includeCost ? view.TotalCost : null,
            ETag = view.ETagToken,
        };
    }

    /// <summary>Maps a lookup match, or the lack of one, to its staff-safe response.</summary>
    /// <param name="match">The matched item, or <see langword="null"/> for the not-found indication.</param>
    /// <returns>The lookup response.</returns>
    public static ItemLookupResponse ToResponse(LookupResult? match)
    {
        if (match is null)
        {
            return new ItemLookupResponse { Found = false };
        }

        return new ItemLookupResponse
        {
            Found = true,
            MatchKind = match.MatchKind.ToString(),
            VariantId = match.VariantId,
            Sku = match.Sku,
            Barcode = match.Barcode,
            VariantName = match.VariantName,
            PieceId = match.PieceId,
            PieceCode = match.PieceCode,
            IsArchived = match.IsArchived,
            OnHand = [.. match.OnHand.Select(entry => new LookupLocationQuantityResponse
            {
                LocationId = entry.LocationId,
                LocationName = entry.LocationName,
                Quantity = entry.Quantity,
            })],
        };
    }

    /// <summary>Maps a movement read model to its response, exposing line cost only to an Owner.</summary>
    /// <param name="view">The movement read model.</param>
    /// <param name="role">The requesting actor's role.</param>
    /// <returns>The movement response.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when <paramref name="view"/> is <see langword="null"/>.</exception>
    public static InventoryMovementResponse ToResponse(InventoryMovementView view, Role role)
    {
        System.ArgumentNullException.ThrowIfNull(view);

        bool includeCost = StaffFieldExclusionPolicy.CanViewOwnerFields(role);
        return new InventoryMovementResponse
        {
            MovementId = view.MovementId,
            MovementType = view.MovementType.ToString(),
            MovementDate = view.MovementDate,
            ActorId = view.ActorId,
            Reason = view.Reason,
            RelatedSaleId = view.RelatedSaleId,
            SourceLocationId = view.SourceLocationId,
            DestinationLocationId = view.DestinationLocationId,
            Lines =
            [
                .. view.Lines.Select(line => new InventoryMovementLineResponse
                {
                    LineId = line.LineId,
                    VariantId = line.VariantId,
                    PieceId = line.PieceId,
                    Quantity = line.Quantity,
                    CarriedCost = includeCost ? line.CarriedCost : null,
                }),
            ],
        };
    }

    /// <summary>Maps a page of read models to the versioned paged response.</summary>
    /// <typeparam name="TView">The read-model item type.</typeparam>
    /// <typeparam name="TContract">The response item type.</typeparam>
    /// <param name="page">The materialized page.</param>
    /// <param name="itemMapper">The per-item mapping.</param>
    /// <returns>The paged response.</returns>
    public static PagedResponse<TContract> ToPagedResponse<TView, TContract>(
        Page<TView> page,
        System.Func<TView, TContract> itemMapper) =>
        CatalogContractMapper.ToPagedResponse(page, itemMapper);

    /// <summary>Parses the optional movement-type filter of the movement list.</summary>
    /// <param name="value">The raw query-string value.</param>
    /// <returns>The movement type, or <see langword="null"/> when no filter was supplied.</returns>
    /// <exception cref="CatalogContractFormatException">Thrown when the value is not a defined movement type.</exception>
    public static MovementType? ParseMovementType(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (System.Enum.TryParse(value.Trim(), ignoreCase: true, out MovementType parsed)
            && System.Enum.IsDefined(parsed)
            && !int.TryParse(value.Trim(), out _))
        {
            return parsed;
        }

        throw new CatalogContractFormatException(
            $"'{value}' is not a recognized movement type. Expected one of: {string.Join(", ", System.Enum.GetNames<MovementType>())}.");
    }

    private static IReadOnlyList<StockLineRequest> ToLines(IReadOnlyList<StockLineContract>? lines) =>
        lines is null
            ? []
            : [.. lines.Select(line => line is null
                ? throw new CatalogContractFormatException("A stock line cannot be null.")
                : new StockLineRequest
                {
                    VariantId = line.VariantId,
                    PieceId = line.PieceId,
                    Quantity = line.Quantity,
                })];
}
