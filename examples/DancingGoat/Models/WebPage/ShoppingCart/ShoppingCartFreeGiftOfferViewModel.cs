using System.Collections.Generic;
using System.Linq;

using CMS.Commerce;

using DancingGoat.Commerce;

namespace DancingGoat.Models;

/// <summary>
/// A free gift offer shown in the cart: what one promotion lets the customer pick from, and how many gifts they can still claim.
/// </summary>
/// <param name="PromotionId">Promotion that offers the gifts.</param>
/// <param name="PromotionName">Display name of the promotion.</param>
/// <param name="ClaimableGifts">Gifts the customer can choose from.</param>
/// <param name="FreeGiftItems">Free gift items of the promotion in the cart, in the order their first gift was claimed.</param>
/// <param name="RemainingQuantity">Amount of the gifts not in the cart yet, offered in the gift picker.</param>
/// <param name="ProductsMeetingMinimumRequirement">Products in the cart that count toward the minimum purchase requirement of the promotion.</param>
public record ShoppingCartFreeGiftOfferViewModel(
    int PromotionId,
    string PromotionName,
    IReadOnlyList<ShoppingCartClaimableFreeGiftViewModel> ClaimableGifts,
    IReadOnlyList<ShoppingCartFreeGiftItemViewModel> FreeGiftItems,
    int RemainingQuantity,
    IReadOnlyList<ProductVariantIdentifier> ProductsMeetingMinimumRequirement)
{
    /// <summary>
    /// Indicates whether the cart shows the gift picker: some gifts the promotion offers are not in the cart yet.
    /// </summary>
    public bool HasRemainingGifts => RemainingQuantity > 0;


    /// <summary>
    /// Gets or sets the content item identifier of the claimable gift the customer tried to claim without picking a variant, so the gift picker opens
    /// and shows the variant error on it. <c>null</c> when there is no such error.
    /// </summary>
    public int? GiftMissingVariantContentItemId { get; set; }


    /// <summary>
    /// Indicates whether the product of the cart line counts toward the minimum purchase requirement of the promotion.
    /// </summary>
    /// <param name="cartItem">Cart line.</param>
    public bool CountsTowardMinimumRequirement(ShoppingCartItemViewModel cartItem) =>
        ProductsMeetingMinimumRequirement.Any(product => product.Identifier == cartItem.ContentItemId && product.VariantIdentifier == cartItem.VariantId);


    /// <summary>
    /// Creates the offer of a promotion shown in the cart.
    /// </summary>
    /// <param name="freeGiftOffer">Free gift offer of the promotion in the calculated cart.</param>
    /// <param name="promotion">Promotion that offers the gifts, <c>null</c> when it is no longer active.</param>
    /// <param name="claimableGifts">Gifts the customer can choose from.</param>
    /// <param name="freeGiftItems">Free gift items of the promotion in the cart.</param>
    /// <param name="remainingQuantity">Amount of the offered gifts not in the cart yet.</param>
    /// <param name="productsMeetingMinimumRequirement">Products in the cart that count toward the minimum purchase requirement of the promotion.</param>
    public static ShoppingCartFreeGiftOfferViewModel GetViewModel(
        ShoppingCartFreeGiftOffer freeGiftOffer,
        PromotionInfo promotion,
        IReadOnlyList<ShoppingCartClaimableFreeGiftViewModel> claimableGifts,
        IReadOnlyList<ShoppingCartFreeGiftItemViewModel> freeGiftItems,
        int remainingQuantity,
        IReadOnlyList<ProductVariantIdentifier> productsMeetingMinimumRequirement)
    {
        return new ShoppingCartFreeGiftOfferViewModel(
            freeGiftOffer.PromotionId,
            promotion?.PromotionDisplayName,
            claimableGifts,
            freeGiftItems,
            remainingQuantity,
            productsMeetingMinimumRequirement);
    }
}
