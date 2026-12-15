using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using CMS.Commerce;
using CMS.ContentEngine;

using DancingGoat.Models;

using Kentico.Xperience.Admin.DigitalCommerce;

using Microsoft.Extensions.Localization;

namespace DancingGoat.Commerce;

/// <summary>
/// Tells which products count toward an active free gift promotion, so that the product listing can mark them
/// with the free gift badge, and builds the free gift messages the product detail advertises.
/// </summary>
/// <remarks>
/// The service evaluates the free gift promotions that use the <see cref="DancingGoatAutomaticFreeGiftPromotionRule"/> or the
/// <see cref="DancingGoatChosenFreeGiftPromotionRule"/>. Promotions with a different promotion rule are not evaluated, because the
/// storefront cannot know what they require. The listing badge is shown also for promotions reserved for registered
/// customers when the visitor is not signed in, so that the offer motivates the visitor to sign in. The product detail
/// then tells the visitor that the promotion requires signing in. The badge does not change the listing price, because
/// the gift depends on the content of the cart.
/// </remarks>
public sealed class FreeGiftEligibilityService
{
    private readonly PromotionRepository promotionRepository;
    private readonly ProductRepository productRepository;
    private readonly ProductNameProvider productNameProvider;
    private readonly IPromotionCustomerEligibilityValidator promotionCustomerEligibilityValidator;
    private readonly BuyerIdentifierRetriever buyerIdentifierRetriever;
    private readonly IPriceFormatter priceFormatter;
    private readonly IStringLocalizer<SharedResources> localizer;


    /// <summary>
    /// Creates a new instance of <see cref="FreeGiftEligibilityService"/>.
    /// </summary>
    public FreeGiftEligibilityService(
        PromotionRepository promotionRepository,
        ProductRepository productRepository,
        ProductNameProvider productNameProvider,
        IPromotionCustomerEligibilityValidator promotionCustomerEligibilityValidator,
        BuyerIdentifierRetriever buyerIdentifierRetriever,
        IPriceFormatter priceFormatter,
        IStringLocalizer<SharedResources> localizer)
    {
        this.promotionRepository = promotionRepository;
        this.productRepository = productRepository;
        this.productNameProvider = productNameProvider;
        this.promotionCustomerEligibilityValidator = promotionCustomerEligibilityValidator;
        this.buyerIdentifierRetriever = buyerIdentifierRetriever;
        this.priceFormatter = priceFormatter;
        this.localizer = localizer;
    }


    /// <summary>
    /// Returns content item identifiers of listed products that count toward an active, coupon-free free gift
    /// promotion. Promotions without at least one published gift product are skipped.
    /// </summary>
    /// <param name="calculationResultItems">Catalog price calculation items of the listed products.</param>
    /// <param name="cancellationToken">Cancellation token to cancel the operation.</param>
    public async Task<ISet<int>> GetFreeGiftProductIds(IEnumerable<DancingGoatPriceCalculationResultItem> calculationResultItems, CancellationToken cancellationToken)
    {
        var requirements = await GetActivePromotionRequirements(cancellationToken);
        var freeGiftProductIds = new HashSet<int>();

        if (requirements.Count == 0)
        {
            return freeGiftProductIds;
        }

        foreach (var item in calculationResultItems)
        {
            if (requirements.Any(requirement => CountsTowardRequirement(requirement, item)))
            {
                freeGiftProductIds.Add(item.ProductIdentifier.Identifier);
            }
        }

        return freeGiftProductIds;
    }


    /// <summary>
    /// Gets the active free gift promotions the product counts toward, each with a message telling the customer
    /// how to get the gift with the product.
    /// </summary>
    /// <param name="calculationResultItem">Catalog calculation item of the product.</param>
    /// <param name="cancellationToken">Cancellation token to cancel the operation.</param>
    /// <returns>
    /// One view model per advertised promotion. The message names the gift, or the gifts to choose from. The message
    /// of a coupon-activated promotion names the coupon code, and the promotion name and description come with it, so
    /// that the customer learns about it. Promotions without at least one published gift product, or whose single item
    /// price requirement the product does not reach, are skipped.
    /// </returns>
    /// <remarks>
    /// The messages are built from the promotion configuration and from the product data the product detail
    /// has already loaded, so no additional price calculation runs.
    /// </remarks>
    public async Task<IReadOnlyList<ProductFreeGiftPromotionViewModel>> GetFreeGiftPromotions(DancingGoatPriceCalculationResultItem calculationResultItem, CancellationToken cancellationToken)
    {
        var promotions = (await promotionRepository.GetAvailablePromotions(PromotionType.FreeGift, null, cancellationToken))
            .Select(promotion => (Promotion: promotion, Configuration: GetConfiguration(promotion)))
            .Where(promotion => promotion.Configuration != null && CountsTowardRequirement(promotion.Configuration.Requirement, calculationResultItem))
            .ToList();

        if (promotions.Count == 0)
        {
            return [];
        }

        var giftNames = await GetGiftNames(promotions.SelectMany(promotion => promotion.Configuration.GiftGuids), cancellationToken);
        var activatingCouponCodes = await promotionRepository.GetActivatingCouponCodes(promotions.Select(promotion => promotion.Promotion.PromotionID), cancellationToken);
        var buyerIdentifier = await buyerIdentifierRetriever.GetCurrentBuyerIdentifier();

        var advertisedPromotions = new List<ProductFreeGiftPromotionViewModel>();

        foreach (var (promotion, configuration) in promotions)
        {
            var promotionGiftNames = configuration.GiftGuids
                .Where(giftNames.ContainsKey)
                .Select(giftGuid => giftNames[giftGuid])
                .ToList();

            // Skip promotions without at least one published gift product.
            if (promotionGiftNames.Count == 0)
            {
                continue;
            }

            string message = GetPromotionMessage(configuration.Requirement, GetRewardText(promotionGiftNames, configuration.Requirement.GiftQuantityPerReward));
            string promotionName = null;
            string promotionDescription = null;

            // A coupon-activated promotion is named and described, so the customer learns about the code.
            if (activatingCouponCodes.TryGetValue(promotion.PromotionID, out string couponCode))
            {
                message = $"{message} {string.Format(localizer["Use the coupon code '{0}' in shopping cart."], couponCode)}";
                promotionName = promotion.PromotionDisplayName;
                promotionDescription = promotion.PromotionDescription;
            }

            if (await RequiresSignIn(promotion, buyerIdentifier, cancellationToken))
            {
                message = $"{message} {localizer["Available only to registered customers - sign in to get it."]}";
            }

            advertisedPromotions.Add(new ProductFreeGiftPromotionViewModel(message, promotionName, promotionDescription));
        }

        return advertisedPromotions;
    }


    /// <summary>
    /// Builds the sentence telling the customer what to buy, and how often the promotion offers the gift.
    /// </summary>
    /// <param name="requirement">Requirement of the promotion.</param>
    /// <param name="rewardText">What the customer gets.</param>
    private string GetPromotionMessage(DancingGoatFreeGiftPromotionRuleProperties requirement, string rewardText)
    {
        bool repeats = requirement.Frequency == FreeGiftPromotionFrequency.Repeat;
        decimal requiredValue = requirement.MinimumRequirementValue;

        if (requirement.MinimumRequirementType == FreeGiftMinimumRequirementType.Quantity)
        {
            int requiredQuantity = (int)Math.Ceiling(requiredValue);

            if (requiredQuantity <= 1)
            {
                return repeats
                    ? string.Format(localizer["For every qualifying product you buy, {0}."], rewardText)
                    : string.Format(localizer["Buy a qualifying product and {0}."], rewardText);
            }

            return repeats
                ? string.Format(localizer["For every {0} qualifying products you buy, {1}."], requiredQuantity, rewardText)
                : string.Format(localizer["Buy {0} or more qualifying products and {1}."], requiredQuantity, rewardText);
        }

        string formattedAmount = priceFormatter.Format(requiredValue, new PriceFormatContext());

        if (requirement.MinimumRequirementType == FreeGiftMinimumRequirementType.ItemPrice)
        {
            return repeats
                ? string.Format(localizer["For every qualifying product priced {0} or more, {1}."], formattedAmount, rewardText)
                : string.Format(localizer["Buy a qualifying product priced {0} or more and {1}."], formattedAmount, rewardText);
        }

        return repeats
            ? string.Format(localizer["For every {0} you spend on qualifying products, {1}."], formattedAmount, rewardText)
            : string.Format(localizer["Spend {0} on qualifying products and {1}."], formattedAmount, rewardText);
    }


    private string GetRewardText(IReadOnlyList<string> giftNames, decimal giftQuantity)
    {
        var formattedGiftNames = string.Join(", ", giftNames);

        if (giftQuantity == 1)
        {
            return giftNames.Count == 1
                ? string.Format(localizer["get a free {0}"], formattedGiftNames)
                : string.Format(localizer["choose a free gift: {0}"], formattedGiftNames);
        }

        var formattedGiftQuantity = giftQuantity.ToString("0.##");

        return giftNames.Count == 1
            ? string.Format(localizer["get {0} × {1} for free"], formattedGiftQuantity, formattedGiftNames)
            : string.Format(localizer["choose a free gift, {0} × one of: {1}"], formattedGiftQuantity, formattedGiftNames);
    }


    private async Task<IReadOnlyDictionary<Guid, string>> GetGiftNames(IEnumerable<Guid> giftGuids, CancellationToken cancellationToken)
    {
        var giftProducts = await productRepository.GetProductsByGuids(giftGuids.Distinct().ToList(), cancellationToken);

        return giftProducts
            .GroupBy(product => (product as IContentItemFieldsSource).SystemFields.ContentItemGUID)
            .ToDictionary(group => group.Key, group => productNameProvider.GetProductName(group.First()));
    }


    private async Task<bool> RequiresSignIn(PromotionInfo promotion, BuyerIdentifier buyerIdentifier, CancellationToken cancellationToken)
    {
        if (!promotion.PromotionCustomerEligibility.Equals(PromotionCustomerEligibility.Registered))
        {
            return false;
        }

        var eligibilityResult = await promotionCustomerEligibilityValidator.Validate(promotion.PromotionCustomerEligibility, buyerIdentifier, cancellationToken);

        return !eligibilityResult.IsEligible;
    }


    private async Task<IReadOnlyList<DancingGoatFreeGiftPromotionRuleProperties>> GetActivePromotionRequirements(CancellationToken cancellationToken)
    {
        var configurations = (await promotionRepository.GetActivePromotions(PromotionType.FreeGift, [], cancellationToken))
            .Select(GetConfiguration)
            .Where(configuration => configuration != null)
            .ToList();

        if (configurations.Count == 0)
        {
            return [];
        }

        var existingGiftGuids = await productRepository.GetExistingProductGuids(configurations.SelectMany(configuration => configuration.GiftGuids).Distinct().ToList(), cancellationToken);

        // Skip promotions without at least one published gift product.
        return [.. configurations
            .Where(configuration => configuration.GiftGuids.Any(existingGiftGuids.Contains))
            .Select(configuration => configuration.Requirement)];
    }


    private static FreeGiftPromotionConfiguration GetConfiguration(PromotionInfo promotion)
    {
        return DancingGoatFreeGiftPromotionRuleUtils.GetPromotionRuleProperties(promotion) switch
        {
            DancingGoatAutomaticFreeGiftPromotionRuleProperties properties => new(properties, [.. properties.FreeGift.Take(1).Select(gift => gift.Identifier)]),
            DancingGoatChosenFreeGiftPromotionRuleProperties properties => new(properties, [.. properties.FreeGifts.Select(gift => gift.Identifier)]),
            _ => null
        };
    }


    private static bool CountsTowardRequirement(DancingGoatFreeGiftPromotionRuleProperties requirement, DancingGoatPriceCalculationResultItem item)
    {
        if (requirement.MinimumRequirementValue <= 0 || requirement.GiftQuantityPerReward <= 0 || !DancingGoatFreeGiftPromotionRuleUtils.IsInScope(requirement, item.ProductData))
        {
            return false;
        }

        return FreeGiftPromotionRuleUtils.GetItemsMeetingMinimumRequirement(requirement, [item]).Count > 0;
    }


    private sealed record FreeGiftPromotionConfiguration(DancingGoatFreeGiftPromotionRuleProperties Requirement, IReadOnlyList<Guid> GiftGuids);
}
