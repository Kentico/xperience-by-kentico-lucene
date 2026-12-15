using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using CMS.Commerce;
using CMS.ContentEngine;

using DancingGoat.Models;

using Kentico.Xperience.Admin.DigitalCommerce;

namespace DancingGoat.Commerce;

/// <summary>
/// Builds the free gift view models of the cart: the free gift offer of every promotion, the free gift items in the cart,
/// and the claimed gifts in the order summary.
/// </summary>
/// <remarks>
/// A free gift offer is the gift picker of one promotion. It lists one claimable gift for every available gift product.
/// The customer picks the variant when claiming the gift. It also shows how many gifts the customer can still claim.
/// </remarks>
public sealed class FreeGiftViewModelProvider
{
    private readonly ProductRepository productRepository;
    private readonly ProductNameProvider productNameProvider;
    private readonly ProductVariantsExtractor productVariantsExtractor;
    private readonly PromotionRepository promotionRepository;


    public FreeGiftViewModelProvider(
        ProductRepository productRepository,
        ProductNameProvider productNameProvider,
        ProductVariantsExtractor productVariantsExtractor,
        PromotionRepository promotionRepository)
    {
        this.productRepository = productRepository;
        this.productNameProvider = productNameProvider;
        this.productVariantsExtractor = productVariantsExtractor;
        this.promotionRepository = promotionRepository;
    }


    /// <summary>Gets the free gift offers of the calculated cart, one for every promotion that offers free gifts.</summary>
    /// <param name="calculationResult">Calculation of the cart after its claimed free gifts were updated.</param>
    /// <param name="shoppingCartData">Data of the cart, after its claimed free gifts were updated.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IReadOnlyList<ShoppingCartFreeGiftOfferViewModel>> GetFreeGiftOffers(DancingGoatPriceCalculationResult calculationResult, ShoppingCartDataModel shoppingCartData, CancellationToken cancellationToken)
    {
        var freeGiftOffers = ShoppingCartFreeGiftOffer.GetShoppingCartFreeGiftOffers(calculationResult.PromotionData.FreeGiftPromotionOffers);
        if (freeGiftOffers.Count == 0)
        {
            return [];
        }

        var productIds = freeGiftOffers
            .SelectMany(freeGiftOffer => freeGiftOffer.ClaimableProducts)
            .Select(productIdentifier => productIdentifier.Identifier)
            .Distinct()
            .ToList();
        var products = await GetProductsById(productIds, cancellationToken);
        var productPageUrls = await productRepository.GetProductPageUrls(productIds, cancellationToken);
        var promotions = await promotionRepository.GetAvailablePromotions(PromotionType.FreeGift, null, cancellationToken);

        List<ShoppingCartFreeGiftOfferViewModel> freeGiftOfferViewModels = [];

        foreach (var freeGiftOffer in freeGiftOffers)
        {
            var claimableGifts = GetClaimableGifts(freeGiftOffer, products, productPageUrls);
            if (claimableGifts.Count == 0)
            {
                continue;
            }

            var promotion = promotions.FirstOrDefault(promotion => promotion.PromotionID == freeGiftOffer.PromotionId);

            freeGiftOfferViewModels.Add(ShoppingCartFreeGiftOfferViewModel.GetViewModel(
                freeGiftOffer,
                promotion,
                claimableGifts,
                GetFreeGiftItems(freeGiftOffer.PromotionId, promotion?.PromotionDisplayName, claimableGifts, shoppingCartData),
                freeGiftOffer.GetRemainingQuantity(shoppingCartData),
                GetProductsMeetingMinimumRequirement(promotion, calculationResult)));
        }

        return freeGiftOfferViewModels;
    }


    /// <summary>
    /// Gets the claimed free gifts shown in the order summary: one for every granted gift product or variant, with the quantity summed over all promotions.
    /// </summary>
    /// <param name="calculationResult">Calculation of the cart, with the granted free gifts.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<IReadOnlyList<ShoppingCartClaimedFreeGiftViewModel>> GetClaimedFreeGifts(DancingGoatPriceCalculationResult calculationResult, CancellationToken cancellationToken)
    {
        var giftItemsByProduct = calculationResult.FreeGiftItems
            .GroupBy(giftItem => giftItem.ProductIdentifier)
            .ToList();
        if (giftItemsByProduct.Count == 0)
        {
            return [];
        }

        var productIds = giftItemsByProduct.Select(giftItems => giftItems.Key.Identifier).Distinct().ToList();
        var products = await GetProductsById(productIds, cancellationToken);
        var productPageUrls = await productRepository.GetProductPageUrls(productIds, cancellationToken);

        List<ShoppingCartClaimedFreeGiftViewModel> claimedFreeGifts = [];

        foreach (var giftItems in giftItemsByProduct)
        {
            var productId = giftItems.Key.Identifier;
            if (!products.TryGetValue(productId, out var product))
            {
                continue;
            }

            claimedFreeGifts.Add(ShoppingCartClaimedFreeGiftViewModel.GetViewModel(product, productNameProvider.GetProductName(product, giftItems.Key.VariantIdentifier),
                productPageUrls.GetValueOrDefault(productId), giftItems.Sum(giftItem => giftItem.Quantity)));
        }

        return claimedFreeGifts;
    }


    private static List<ShoppingCartFreeGiftItemViewModel> GetFreeGiftItems(int promotionId, string promotionName, IReadOnlyList<ShoppingCartClaimableFreeGiftViewModel> claimableGifts, ShoppingCartDataModel shoppingCartData)
    {
        List<ShoppingCartFreeGiftItemViewModel> freeGiftItemViewModels = [];

        var freeGiftClaimsByProduct = shoppingCartData.FreeGiftClaims
            .Where(freeGiftClaim => freeGiftClaim.PromotionId == promotionId)
            .GroupBy(freeGiftClaim => freeGiftClaim.ProductIdentifier);

        foreach (var productFreeGiftClaims in freeGiftClaimsByProduct)
        {
            var claimableGift = claimableGifts.FirstOrDefault(claimableGift => claimableGift.ContentItemId == productFreeGiftClaims.Key.Identifier);
            if (claimableGift != null)
            {
                freeGiftItemViewModels.Add(ShoppingCartFreeGiftItemViewModel.GetViewModel(promotionId, promotionName, claimableGift, productFreeGiftClaims.Count(), productFreeGiftClaims.Key.VariantIdentifier));
            }
        }

        return freeGiftItemViewModels;
    }


    private List<ShoppingCartClaimableFreeGiftViewModel> GetClaimableGifts(ShoppingCartFreeGiftOffer freeGiftOffer, IReadOnlyDictionary<int, IProductFields> products, IReadOnlyDictionary<int, string> productPageUrls)
    {
        List<ShoppingCartClaimableFreeGiftViewModel> claimableGifts = [];

        foreach (var productIdentifiers in freeGiftOffer.ClaimableProducts.GroupBy(productIdentifier => productIdentifier.Identifier))
        {
            if (!products.TryGetValue(productIdentifiers.Key, out var product))
            {
                continue;
            }

            var variantIds = productIdentifiers
                .Where(productIdentifier => productIdentifier.VariantIdentifier.HasValue)
                .Select(productIdentifier => productIdentifier.VariantIdentifier.Value);

            claimableGifts.Add(ShoppingCartClaimableFreeGiftViewModel.GetViewModel(product, productPageUrls.GetValueOrDefault(productIdentifiers.Key), variantIds,
                productVariantsExtractor.ExtractVariantsValue(product), productVariantsExtractor.ExtractVariantsSKUCode(product)));
        }

        return claimableGifts;
    }


    private static IReadOnlyList<ProductVariantIdentifier> GetProductsMeetingMinimumRequirement(PromotionInfo promotion, DancingGoatPriceCalculationResult calculationResult)
    {
        if (promotion == null)
        {
            return [];
        }

        var ruleProperties = DancingGoatFreeGiftPromotionRuleUtils.GetPromotionRuleProperties(promotion);
        if (ruleProperties == null)
        {
            return [];
        }

        var scopeItems = calculationResult.Items.Where(item => DancingGoatFreeGiftPromotionRuleUtils.IsInScope(ruleProperties, item.ProductData));

        return [.. FreeGiftPromotionRuleUtils.GetItemsMeetingMinimumRequirement(ruleProperties, scopeItems)
            .Select(item => item.ProductIdentifier)
            .Cast<ProductVariantIdentifier>()];
    }


    private async Task<Dictionary<int, IProductFields>> GetProductsById(IEnumerable<int> productIds, CancellationToken cancellationToken)
    {
        var products = await productRepository.GetProductsByIds(productIds, cancellationToken);

        return products.ToDictionary(product => (product as IContentItemFieldsSource).SystemFields.ContentItemID);
    }
}
