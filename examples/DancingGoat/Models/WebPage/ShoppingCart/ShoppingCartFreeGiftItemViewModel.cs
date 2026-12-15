using System.Collections.Generic;
using System.Linq;

namespace DancingGoat.Models;

/// <summary>
/// A free gift in the cart.
/// </summary>
/// <remarks>
/// The customer cannot change the quantity of a gift. For a promotion that repeats, the customer can claim different gifts,
/// and the gifts of the same gift product or its variant share the line.
/// </remarks>
/// <param name="PromotionId">Promotion that offers the gift.</param>
/// <param name="PromotionName">Display name of the promotion, shown next to the SKU.</param>
/// <param name="ContentItemId">Content item identifier of the gift product.</param>
/// <param name="Name">Name of the gift product, without the variant name.</param>
/// <param name="ImageUrl">Image of the gift product.</param>
/// <param name="DetailUrl">Page of the gift product.</param>
/// <param name="Sku">SKU code of the picked variant, or of the product when it has no variants.</param>
/// <param name="ListPrice">Catalog price of the gifts on the line, shown crossed out next to "Free".</param>
/// <param name="Quantity">Amount of the gift on the line.</param>
/// <param name="Variants">Variants the customer can pick, empty for a product without variants.</param>
/// <param name="SelectedVariantId">Variant the customer picked, <c>null</c> when the product has no variants.</param>
public record ShoppingCartFreeGiftItemViewModel(
    int PromotionId,
    string PromotionName,
    int ContentItemId,
    string Name,
    string ImageUrl,
    string DetailUrl,
    string Sku,
    decimal ListPrice,
    int Quantity,
    IReadOnlyList<ShoppingCartFreeGiftVariantViewModel> Variants,
    int? SelectedVariantId)
{
    /// <summary>
    /// Indicates whether the gift product has variants to pick from.
    /// </summary>
    public bool HasVariants => Variants.Count > 0;


    /// <summary>
    /// Creates the cart line of a claimable gift the cart holds.
    /// </summary>
    /// <param name="promotionId">Promotion the gift was claimed from.</param>
    /// <param name="promotionName">Display name of the promotion.</param>
    /// <param name="claimableGift">Claimable gift of the promotion.</param>
    /// <param name="quantity">Amount of the gift on the line.</param>
    /// <param name="selectedVariantId">Variant the customer picked, <c>null</c> when the product has no variants.</param>
    public static ShoppingCartFreeGiftItemViewModel GetViewModel(
        int promotionId,
        string promotionName,
        ShoppingCartClaimableFreeGiftViewModel claimableGift,
        int quantity,
        int? selectedVariantId)
    {
        var sku = claimableGift.Variants.FirstOrDefault(variant => variant.VariantId == selectedVariantId)?.Sku ?? claimableGift.Sku;

        return new ShoppingCartFreeGiftItemViewModel(
            promotionId,
            promotionName,
            claimableGift.ContentItemId,
            claimableGift.Name,
            claimableGift.ImageUrl,
            claimableGift.DetailUrl,
            sku,
            claimableGift.UnitPrice * quantity,
            quantity,
            claimableGift.Variants,
            selectedVariantId);
    }
}
