using System;
using System.Collections.Generic;
using System.Linq;

using CMS.Commerce;

namespace DancingGoat.Commerce;

/// <summary>
/// Free gift offer of one promotion in the calculated cart.
/// </summary>
/// <param name="PromotionId">Promotion that offers the gifts.</param>
/// <param name="ClaimableQuantity">Quantity of free gifts the customer can claim, summed over the promotion offers, the claimed gifts included.</param>
/// <param name="ClaimableProducts">Gift products, or product variants, the customer can claim.</param>
public sealed record ShoppingCartFreeGiftOffer(
    int PromotionId,
    int ClaimableQuantity,
    IReadOnlyList<ProductVariantIdentifier> ClaimableProducts)
{
    /// <summary>
    /// Gets the promotion offers of the calculated cart grouped by promotion.
    /// </summary>
    /// <param name="promotionOffers">Promotion offers of the calculated cart.</param>
    public static IReadOnlyList<ShoppingCartFreeGiftOffer> GetShoppingCartFreeGiftOffers(IEnumerable<IPriceCalculationFreeGiftPromotionOffer<FreeGiftPromotionOffer>> promotionOffers)
    {
        return [.. promotionOffers
            .GroupBy(promotionOffer => promotionOffer.PromotionID, promotionOffer => promotionOffer.PromotionOffer)
            .Select(promotionOfferGroup => new ShoppingCartFreeGiftOffer(
                promotionOfferGroup.Key,
                (int)promotionOfferGroup.Sum(promotionOffer => promotionOffer.ClaimableQuantity),
                [.. promotionOfferGroup.SelectMany(promotionOffer => promotionOffer.ClaimableProducts).Cast<ProductVariantIdentifier>().Distinct()]))];
    }


    /// <summary>
    /// Gets the quantity of free gifts the customer has not claimed yet.
    /// </summary>
    /// <param name="shoppingCartData">Data of the cart with the claimed free gifts.</param>
    public int GetRemainingQuantity(ShoppingCartDataModel shoppingCartData)
    {
        var claimedQuantity = shoppingCartData.FreeGiftClaims.Count(freeGiftClaim => freeGiftClaim.PromotionId == PromotionId);

        return Math.Max(0, ClaimableQuantity - claimedQuantity);
    }
}
