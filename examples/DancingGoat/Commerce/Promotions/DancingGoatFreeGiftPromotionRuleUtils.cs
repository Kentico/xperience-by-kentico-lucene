using System;
using System.Collections.Generic;
using System.Linq;

using CMS.Commerce;
using CMS.ContentEngine;

using DancingGoat.Models;

using Kentico.Xperience.Admin.DigitalCommerce;

namespace DancingGoat.Commerce;

/// <summary>
/// Utility methods and constants shared by the DancingGoat free gift promotion rules.
/// </summary>
public static class DancingGoatFreeGiftPromotionRuleUtils
{
    /// <summary>
    /// Scope value that counts every cart item toward the requirement.
    /// </summary>
    public const string SCOPE_ANY_PRODUCT = "any";

    /// <summary>
    /// Scope value for category-based requirements.
    /// </summary>
    public const string SCOPE_CATEGORIES = "categories";

    /// <summary>
    /// Scope value for product-based requirements.
    /// </summary>
    public const string SCOPE_PRODUCTS = "products";

    /// <summary>
    /// Scope value for tag-based requirements.
    /// </summary>
    public const string SCOPE_TAGS = "tags";


    /// <summary>
    /// Determines whether the given product is in the promotion's scope.
    /// </summary>
    /// <param name="properties">Properties holding the scope configuration to evaluate against.</param>
    /// <param name="productData">Product data to check.</param>
    /// <returns><c>true</c> if the product is in the scope, otherwise <c>false</c>.</returns>
    public static bool IsInScope(DancingGoatFreeGiftPromotionRuleProperties properties, DancingGoatProductData productData)
    {
        return properties.Scope.Equals(SCOPE_ANY_PRODUCT, StringComparison.InvariantCultureIgnoreCase)
            || properties.Scope.Equals(SCOPE_CATEGORIES, StringComparison.InvariantCultureIgnoreCase) && productData.Categories.Intersect(properties.ProductCategories).Any()
            || properties.Scope.Equals(SCOPE_TAGS, StringComparison.InvariantCultureIgnoreCase) && productData.Tags.Intersect(properties.ProductTags).Any()
            || properties.Scope.Equals(SCOPE_PRODUCTS, StringComparison.InvariantCultureIgnoreCase) && properties.Products.Select(product => product.Identifier).Contains(productData.ContentItemGuid);
    }


    /// <summary>
    /// Reads the properties of a free gift promotion rule.
    /// </summary>
    /// <param name="promotion">Free gift promotion.</param>
    /// <returns>The rule properties, or <c>null</c> for a promotion with a different rule.</returns>
    public static DancingGoatFreeGiftPromotionRuleProperties GetPromotionRuleProperties(PromotionInfo promotion)
    {
        if (string.Equals(promotion.PromotionRuleIdentifier, DancingGoatAutomaticFreeGiftPromotionRule.IDENTIFIER, StringComparison.InvariantCultureIgnoreCase))
        {
            return promotion.GetPromotionRuleProperties<DancingGoatAutomaticFreeGiftPromotionRuleProperties>() ?? new DancingGoatAutomaticFreeGiftPromotionRuleProperties();
        }

        if (string.Equals(promotion.PromotionRuleIdentifier, DancingGoatChosenFreeGiftPromotionRule.IDENTIFIER, StringComparison.InvariantCultureIgnoreCase))
        {
            return promotion.GetPromotionRuleProperties<DancingGoatChosenFreeGiftPromotionRuleProperties>() ?? new DancingGoatChosenFreeGiftPromotionRuleProperties();
        }

        return null;
    }


    /// <summary>
    /// Gets the trigger items of each reward. The cheapest units that count toward the requirement trigger the rewards first.
    /// </summary>
    /// <param name="properties">Properties holding the minimum purchase requirement.</param>
    /// <param name="items">The cart items in the promotion's scope.</param>
    /// <param name="rewardCount">The number of rewards, see <see cref="FreeGiftPromotionRuleUtils.GetRewardCount"/>.</param>
    /// <returns>
    /// One list of trigger items for every reward. The units for one reward depend on the requirement type:
    /// <see cref="FreeGiftMinimumRequirementType.Quantity"/> takes the required quantity of units,
    /// <see cref="FreeGiftMinimumRequirementType.ItemPrice"/> takes one unit,
    /// <see cref="FreeGiftMinimumRequirementType.Price"/> takes none, because the purchase amount triggers the rewards, not particular units.
    /// </returns>
    public static IEnumerable<IReadOnlyList<PromotionTriggerItem>> GetTriggerItemsByReward(
        FreeGiftPromotionRuleProperties properties,
        IEnumerable<IPriceCalculationResultItem<ProductIdentifier, ProductData>> items,
        int rewardCount)
    {
        var triggerUnitsPerReward = properties.MinimumRequirementType switch
        {
            FreeGiftMinimumRequirementType.Quantity => (int)properties.MinimumRequirementValue,
            FreeGiftMinimumRequirementType.Price => 0,
            FreeGiftMinimumRequirementType.ItemPrice => 1,
            _ => 0
        };

        // One entry for every unit that counts toward the requirement, so each reward can take its units one by one.
        var units = items
            .SelectMany(item => GetUnitPricesMeetingMinimumRequirement(properties, item)
                .Select(unitPrice => (item.ProductIdentifier, UnitPrice: unitPrice)))
            .OrderBy(unit => unit.UnitPrice)
            .Select(unit => unit.ProductIdentifier)
            .ToList();

        return Enumerable.Range(0, rewardCount)
            .Select(reward => units
                .Skip(reward * triggerUnitsPerReward)
                .Take(triggerUnitsPerReward)
                .GroupBy(productIdentifier => productIdentifier)
                .Select(productUnits => new PromotionTriggerItem { ProductIdentifier = productUnits.Key, Quantity = productUnits.Count() })
                .ToList());
    }


    /// <summary>
    /// Gets the identifiers the customer can choose the gift from.
    /// </summary>
    /// <param name="product">Gift product.</param>
    /// <param name="productVariantsExtractor">Extractor of the product variants.</param>
    /// <returns>All variants of a product with variants, otherwise the product itself.</returns>
    public static IReadOnlyList<ProductIdentifier> GetGiftProductIdentifiers(IProductFields product, ProductVariantsExtractor productVariantsExtractor)
    {
        var contentItemId = (product as IContentItemFieldsSource).SystemFields.ContentItemID;

        var variantIds = productVariantsExtractor.ExtractVariantsValue(product).Keys;
        if (variantIds.Count == 0)
        {
            return [new ProductVariantIdentifier { Identifier = contentItemId }];
        }

        return variantIds
            .Select(variantId => new ProductVariantIdentifier { Identifier = contentItemId, VariantIdentifier = variantId })
            .ToList();
    }


    private static IEnumerable<decimal> GetUnitPricesMeetingMinimumRequirement(FreeGiftPromotionRuleProperties properties, IPriceCalculationResultItem<ProductIdentifier, ProductData> item)
    {
        var appliedCartItemCandidates = item.PromotionData.CartItemPromotionCandidates
            .Where(candidate => candidate.Applied)
            .Select(candidate => candidate.PromotionCandidate)
            .ToList();
        var catalogUnitDiscount = item.PromotionData.CatalogPromotionCandidates.FirstOrDefault(candidate => candidate.Applied)?.PromotionCandidate.UnitPriceDiscountAmount ?? 0;
        var remainingQuantity = item.Quantity - appliedCartItemCandidates.Sum(candidate => candidate.DiscountedQuantity);

        var unitPrices = appliedCartItemCandidates
            .SelectMany(candidate => Enumerable.Repeat(item.ProductData.UnitPrice - candidate.UnitPriceDiscountAmount, (int)candidate.DiscountedQuantity))
            .Concat(Enumerable.Repeat(item.ProductData.UnitPrice - catalogUnitDiscount, (int)remainingQuantity));

        if (properties.MinimumRequirementType != FreeGiftMinimumRequirementType.ItemPrice)
        {
            return unitPrices;
        }

        return unitPrices.Where(unitPrice => unitPrice >= properties.MinimumRequirementValue);
    }
}
