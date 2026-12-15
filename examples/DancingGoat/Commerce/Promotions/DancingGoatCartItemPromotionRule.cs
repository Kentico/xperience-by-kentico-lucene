using System;
using System.Collections.Generic;
using System.Linq;

using CMS.Commerce;

using DancingGoat.Commerce;

using Kentico.Xperience.Admin.DigitalCommerce;

[assembly: RegisterPromotionRule<DancingGoatCartItemPromotionRule>(DancingGoatCartItemPromotionRule.IDENTIFIER, PromotionType.CartItem, "{$dancinggoat.cartitempromotionrule.sample.name$}")]

namespace DancingGoat.Commerce;

/// <summary>
/// Represents a cart item promotion rule for the DancingGoat demo site.
/// </summary>
/// <remarks>
/// This is a sample implementation demonstrating how to create a custom cart item promotion rule.
/// The rule discounts the cheapest items when the cart items in the promotion's <see cref="DancingGoatCartItemPromotionRuleProperties.Scope"/>
/// reach the minimum purchase requirement. The base class's
/// <see cref="CartItemPromotionRule{TPromotionRuleProperties, TPriceCalculationRequest, TPriceCalculationResult}.GetDiscountedQuantity"/>
/// method counts the discounted items, and its <see cref="CartItemPromotionRule{TPromotionRuleProperties, TPriceCalculationRequest, TPriceCalculationResult}.GetDiscountAmount"/>
/// method calculates the discount of each item.
/// </remarks>
public sealed class DancingGoatCartItemPromotionRule : CartItemPromotionRule<DancingGoatCartItemPromotionRuleProperties, DancingGoatPriceCalculationRequest, DancingGoatPriceCalculationResult>
{
    /// <summary>
    /// Unique identifier for this promotion rule.
    /// </summary>
    public const string IDENTIFIER = "DancingGoatCartItemPromotionRule";


    /// <summary>
    /// Gets the promotion candidates that discount the cheapest items in the promotion rule's scope.
    /// </summary>
    /// <param name="calculationData">Price calculation data containing the cart items.</param>
    /// <returns>
    /// One promotion candidate for every cart line containing a discounted item.
    /// Returns an empty list if the cart items in the promotion rule's scope do not meet the minimum purchase requirement.
    /// </returns>
    public override IReadOnlyList<CartItemPromotionCandidate> GetPromotionCandidates(IPriceCalculationData<DancingGoatPriceCalculationRequest, DancingGoatPriceCalculationResult> calculationData)
    {
        var scopeItems = calculationData.Result.Items
            .Where(item => DancingGoatCartItemPromotionRuleUtils.IsInScope(Properties, item.ProductData))
            .ToList();

        var discountedUnitsCount = GetDiscountedQuantity(scopeItems);
        if (discountedUnitsCount == 0)
        {
            return [];
        }

        return CreateCandidatesForCheapestUnits(scopeItems, GetItemsMeetingMinimumRequirement(scopeItems), discountedUnitsCount);
    }


    /// <summary>
    /// Discounts the cheapest <paramref name="discountedUnitsCount"/> units in the promotion rule's scope and returns one candidate for
    /// every cart line that holds a discounted unit.
    /// </summary>
    /// <param name="scopeItems">The cart items in the promotion rule's scope, whose units can get the discount.</param>
    /// <param name="itemsMeetingMinimumRequirement">The cart items whose full-priced units can trigger the discount.</param>
    /// <param name="discountedUnitsCount">The number of units to discount.</param>
    /// <remarks>
    /// The units are ordered by their list price, regardless of the catalog discounts.
    /// Every discounted unit records the full-priced units that triggered it as trigger items: the other units of the required quantity for a minimum quantity,
    /// and one unit priced at the value or more for a minimum item price. For a minimum purchase amount, the candidates have no trigger items,
    /// because the purchase amount triggers the discount, not particular units.
    /// </remarks>
    private IReadOnlyList<CartItemPromotionCandidate> CreateCandidatesForCheapestUnits(
        IEnumerable<IPriceCalculationResultItem<ProductIdentifier, ProductData>> scopeItems,
        IReadOnlyCollection<IPriceCalculationResultItem<ProductIdentifier, ProductData>> itemsMeetingMinimumRequirement,
        int discountedUnitsCount)
    {
        var discountedLines = new List<(IPriceCalculationResultItem<ProductIdentifier, ProductData> Item, int DiscountedQuantity)>();
        var fullPricedUnits = new List<ProductIdentifier>();

        var unitsToDiscount = discountedUnitsCount;

        foreach (var item in scopeItems.OrderBy(item => item.ProductData.UnitPrice))
        {
            var itemUnits = (int)item.Quantity;

            var discountedQuantity = Math.Min(unitsToDiscount, itemUnits);
            if (discountedQuantity > 0)
            {
                discountedLines.Add((item, discountedQuantity));
                unitsToDiscount -= discountedQuantity;
            }

            if (itemsMeetingMinimumRequirement.Contains(item))
            {
                var fullPricedQuantity = itemUnits - discountedQuantity;
                for (var i = 0; i < fullPricedQuantity; i++)
                {
                    fullPricedUnits.Add(item.ProductIdentifier);
                }
            }
        }

        var fullPricedUnitsPerDiscountedUnit = Properties.MinimumRequirementType switch
        {
            CartItemMinimumRequirementType.Quantity => (int)Properties.MinimumRequirementValue - 1,
            CartItemMinimumRequirementType.Price => 0,
            CartItemMinimumRequirementType.ItemPrice => 1,
            _ => 0
        };
        var takenFullPricedUnitsCount = 0;

        var candidates = new List<CartItemPromotionCandidate>();

        foreach (var (item, discountedQuantity) in discountedLines)
        {
            var triggerUnitsCount = discountedQuantity * fullPricedUnitsPerDiscountedUnit;
            var triggerUnits = fullPricedUnits.Skip(takenFullPricedUnitsCount).Take(triggerUnitsCount);

            takenFullPricedUnitsCount += triggerUnitsCount;

            candidates.Add(new CartItemPromotionCandidate
            {
                ProductIdentifier = item.ProductIdentifier,
                UnitPriceDiscountAmount = GetDiscountAmount(item.ProductData.UnitPrice),
                DiscountedQuantity = discountedQuantity,
                PromotionTriggerItems = triggerUnits
                    .GroupBy(productIdentifier => productIdentifier)
                    .Select(group => new PromotionTriggerItem
                    {
                        ProductIdentifier = group.Key,
                        Quantity = group.Count()
                    })
                    .ToList()
            });
        }

        return candidates;
    }
}
