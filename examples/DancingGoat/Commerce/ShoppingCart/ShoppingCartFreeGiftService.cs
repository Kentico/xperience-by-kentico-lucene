using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using CMS.Commerce;

using DancingGoat.Helpers;

namespace DancingGoat.Commerce;

/// <summary>
/// Manages the free gifts in the shopping cart: claims, changes and removes the gifts the customer picks, and keeps the claimed gifts
/// in line with the free gifts the promotions offer and the price calculation grants.
/// </summary>
public sealed class ShoppingCartFreeGiftService
{
    private readonly PromotionRepository promotionRepository;


    public ShoppingCartFreeGiftService(PromotionRepository promotionRepository)
    {
        this.promotionRepository = promotionRepository;
    }


    /// <summary>
    /// Updates the free gift claims in the cart data to match the calculated cart.
    /// Removes the claimed gifts the price calculation did not grant and claims the gifts of automatic free gift promotions.
    /// </summary>
    /// <param name="shoppingCartData">Data of the cart.</param>
    /// <param name="calculationResult">Calculation of the cart.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task UpdateFreeGiftClaims(ShoppingCartDataModel shoppingCartData, DancingGoatPriceCalculationResult calculationResult, CancellationToken cancellationToken)
    {
        RemoveNotGrantedFreeGiftClaims(shoppingCartData, calculationResult.FreeGiftItems);
        await ClaimFreeGiftsOfAutomaticPromotions(shoppingCartData, calculationResult.PromotionData.FreeGiftPromotionOffers, cancellationToken);
    }


    /// <summary>
    /// Claims a free gift from the promotion.
    /// </summary>
    /// <param name="shoppingCartData">Data of the cart.</param>
    /// <param name="calculationResult">Calculation of the cart.</param>
    /// <param name="promotionId">Promotion that offers the gift.</param>
    /// <param name="productIdentifier">Gift product or its variant the customer picked.</param>
    /// <returns>
    /// <see cref="FreeGiftClaimResult.Claimed"/> when the gift was claimed.
    /// <see cref="FreeGiftClaimResult.VariantNotSelected"/> when the gift product has variants and the customer picked none.
    /// <see cref="FreeGiftClaimResult.NotClaimable"/> when the promotion does not offer the gift.
    /// </returns>
    public FreeGiftClaimResult ClaimFreeGift(
        ShoppingCartDataModel shoppingCartData,
        DancingGoatPriceCalculationResult calculationResult,
        int promotionId,
        ProductVariantIdentifier productIdentifier)
    {
        var freeGiftOffer = GetFreeGiftOffer(calculationResult, promotionId);
        if (freeGiftOffer == null)
        {
            return FreeGiftClaimResult.NotClaimable;
        }

        if (!freeGiftOffer.ClaimableProducts.Contains(productIdentifier))
        {
            var isVariantMissing = productIdentifier.VariantIdentifier == null
                && freeGiftOffer.ClaimableProducts.Any(giftProduct => giftProduct.Identifier == productIdentifier.Identifier);

            return isVariantMissing ? FreeGiftClaimResult.VariantNotSelected : FreeGiftClaimResult.NotClaimable;
        }

        shoppingCartData.DeclinedFreeGiftPromotions.Remove(promotionId);
        shoppingCartData.ClaimFreeGift(promotionId, productIdentifier);

        return FreeGiftClaimResult.Claimed;
    }


    /// <summary>
    /// Changes the variant of a free gift item the customer claimed.
    /// </summary>
    /// <param name="shoppingCartData">Data of the cart.</param>
    /// <param name="calculationResult">Calculation of the cart.</param>
    /// <param name="promotionId">Promotion that offers the gift.</param>
    /// <param name="currentProductIdentifier">Gift product and its current variant of the free gift item.</param>
    /// <param name="newVariantId">Variant the customer picked.</param>
    public void ChangeFreeGiftVariant(
        ShoppingCartDataModel shoppingCartData,
        DancingGoatPriceCalculationResult calculationResult,
        int promotionId,
        ProductVariantIdentifier currentProductIdentifier,
        int newVariantId)
    {
        var newProductIdentifier = new ProductVariantIdentifier { Identifier = currentProductIdentifier.Identifier, VariantIdentifier = newVariantId };
        var isNewVariantOffered = GetFreeGiftOffer(calculationResult, promotionId)?.ClaimableProducts.Contains(newProductIdentifier) ?? false;
        if (isNewVariantOffered)
        {
            shoppingCartData.ChangeClaimedFreeGiftVariant(promotionId, currentProductIdentifier, newProductIdentifier);
        }
    }


    /// <summary>
    /// Removes a claimed free gift item from the cart.
    /// </summary>
    /// <param name="shoppingCartData">Data of the cart.</param>
    /// <param name="promotionId">Promotion that offers the gift.</param>
    /// <param name="productIdentifier">Gift product or its variant of the free gift item.</param>
    public void RemoveFreeGiftItem(ShoppingCartDataModel shoppingCartData, int promotionId, ProductVariantIdentifier productIdentifier)
    {
        shoppingCartData.FreeGiftClaims.RemoveAll(freeGiftClaim => freeGiftClaim.PromotionId == promotionId && freeGiftClaim.ProductIdentifier == productIdentifier);
        shoppingCartData.DeclineFreeGiftPromotion(promotionId);
    }


    /// <summary>
    /// Removes the claimed free gift items reported by <see cref="OrderFreeGiftsNotGrantedException"/> from the cart.
    /// </summary>
    /// <param name="shoppingCartData">Data of the cart.</param>
    /// <param name="notGrantedGifts">Free gift items the price calculation did not grant.</param>
    public void RemoveNotGrantedFreeGiftItems(ShoppingCartDataModel shoppingCartData, IReadOnlyCollection<NotGrantedFreeGift> notGrantedGifts)
    {
        foreach (var notGrantedGift in notGrantedGifts)
        {
            if (notGrantedGift.ProductIdentifier is ProductVariantIdentifier productIdentifier)
            {
                RemoveFreeGiftItem(shoppingCartData, notGrantedGift.PromotionID, productIdentifier);
            }
        }
    }


    private static void RemoveNotGrantedFreeGiftClaims(ShoppingCartDataModel shoppingCartData, IEnumerable<DancingGoatPriceCalculationResultFreeGiftItem> grantedGiftItems)
    {
        var grantedQuantities = grantedGiftItems
            .GroupBy(giftItem => (giftItem.PromotionData.FreeGiftPromotionOffer.PromotionID, giftItem.ProductIdentifier))
            .ToDictionary(giftItems => giftItems.Key, giftItems => (int)giftItems.Sum(giftItem => giftItem.Quantity));

        var notGrantedFreeGiftClaims = shoppingCartData.FreeGiftClaims
            .GroupBy(freeGiftClaim => (freeGiftClaim.PromotionId, freeGiftClaim.ProductIdentifier))
            .SelectMany(itemFreeGiftClaims => itemFreeGiftClaims.TakeLast(itemFreeGiftClaims.Count() - grantedQuantities.GetValueOrDefault(itemFreeGiftClaims.Key)))
            .ToList();

        shoppingCartData.FreeGiftClaims.RemoveAll(notGrantedFreeGiftClaims.Contains);
    }


    private static ShoppingCartFreeGiftOffer GetFreeGiftOffer(DancingGoatPriceCalculationResult calculationResult, int promotionId)
    {
        return ShoppingCartFreeGiftOffer.GetShoppingCartFreeGiftOffers(calculationResult.PromotionData.FreeGiftPromotionOffers)
            .FirstOrDefault(freeGiftOffer => freeGiftOffer.PromotionId == promotionId);
    }


    private async Task ClaimFreeGiftsOfAutomaticPromotions(ShoppingCartDataModel shoppingCartData,
        IEnumerable<IPriceCalculationFreeGiftPromotionOffer<FreeGiftPromotionOffer>> promotionOffers, CancellationToken cancellationToken)
    {
        var freeGiftOffers = ShoppingCartFreeGiftOffer.GetShoppingCartFreeGiftOffers(promotionOffers);
        var offeredPromotionIds = freeGiftOffers.Select(freeGiftOffer => freeGiftOffer.PromotionId).ToHashSet();

        // A promotion that no longer offers free gifts stops being declined, so its gifts are claimed automatically the next time it offers them.
        shoppingCartData.DeclinedFreeGiftPromotions.RemoveAll(promotionId => !offeredPromotionIds.Contains(promotionId));

        var automaticPromotionIds = await GetAutomaticPromotionIds(cancellationToken);

        foreach (var freeGiftOffer in freeGiftOffers.Where(freeGiftOffer => IsClaimedAutomatically(freeGiftOffer, automaticPromotionIds, shoppingCartData)))
        {
            var unclaimedQuantity = freeGiftOffer.GetRemainingQuantity(shoppingCartData);
            shoppingCartData.ClaimFreeGift(freeGiftOffer.PromotionId, freeGiftOffer.ClaimableProducts[0], unclaimedQuantity);
        }
    }


    private static bool IsClaimedAutomatically(ShoppingCartFreeGiftOffer freeGiftOffer, IReadOnlySet<int> automaticPromotionIds, ShoppingCartDataModel shoppingCartData)
    {
        var isAutomaticPromotion = automaticPromotionIds.Contains(freeGiftOffer.PromotionId);
        var isDeclined = shoppingCartData.DeclinedFreeGiftPromotions.Contains(freeGiftOffer.PromotionId);

        // Only products without variants can be claimed automatically.
        var hasVariants = freeGiftOffer.ClaimableProducts.Any(productIdentifier => productIdentifier.VariantIdentifier.HasValue);

        return isAutomaticPromotion && !isDeclined && !hasVariants;
    }


    private async Task<IReadOnlySet<int>> GetAutomaticPromotionIds(CancellationToken cancellationToken)
    {
        var automaticPromotions = await promotionRepository.GetAvailablePromotions(PromotionType.FreeGift, DancingGoatAutomaticFreeGiftPromotionRule.IDENTIFIER, cancellationToken);

        return automaticPromotions.Select(promotion => promotion.PromotionID).ToHashSet();
    }
}
