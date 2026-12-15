using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using CMS.Commerce;

using DancingGoat.Commerce;

using Kentico.Xperience.Admin.DigitalCommerce;

[assembly: RegisterPromotionRule<DancingGoatChosenFreeGiftPromotionRule>(DancingGoatChosenFreeGiftPromotionRule.IDENTIFIER, PromotionType.FreeGift, "{$dancinggoat.chosenfreegiftpromotionrule.name$}")]

namespace DancingGoat.Commerce;

/// <summary>
/// Represents a free gift promotion rule for the DancingGoat demo site that lets the customer choose the gift from several products.
/// </summary>
/// <remarks>
/// This is a sample implementation demonstrating how to create a custom free gift promotion rule.
/// The rule offers the gifts when the cart items in the promotion's <see cref="DancingGoatFreeGiftPromotionRuleProperties.Scope"/>
/// reach the minimum purchase requirement. The base class's
/// <see cref="FreeGiftPromotionRule{TPromotionRuleProperties, TPriceCalculationRequest, TPriceCalculationResult}.GetRewardCount"/>
/// method counts the rewards, and the rule offers <see cref="FreeGiftPromotionRuleProperties.GiftQuantityPerReward"/> of the gift products for every reward.
/// <para>
/// The price calculation grants only the gifts the customer claimed. The customer claims the gifts from this rule manually in the shopping cart.
/// </para>
/// </remarks>
public sealed class DancingGoatChosenFreeGiftPromotionRule : FreeGiftPromotionRule<DancingGoatChosenFreeGiftPromotionRuleProperties, DancingGoatPriceCalculationRequest, DancingGoatPriceCalculationResult>
{
    /// <summary>
    /// Unique identifier for this promotion rule.
    /// </summary>
    public const string IDENTIFIER = "DancingGoatChosenFreeGiftPromotionRule";


    private readonly ProductRepository productRepository;
    private readonly ProductVariantsExtractor productVariantsExtractor;


    /// <summary>
    /// Initializes a new instance of the <see cref="DancingGoatChosenFreeGiftPromotionRule"/> class.
    /// </summary>
    public DancingGoatChosenFreeGiftPromotionRule(ProductRepository productRepository, ProductVariantsExtractor productVariantsExtractor)
    {
        this.productRepository = productRepository;
        this.productVariantsExtractor = productVariantsExtractor;
    }


    /// <summary>
    /// Gets the promotion offers for the cart items in the promotion's scope.
    /// </summary>
    /// <param name="calculationData">Price calculation data containing the cart items.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>
    /// One promotion offer for every reward.
    /// An empty list if the cart items do not reach the minimum purchase requirement or none of the gift products exist.
    /// </returns>
    public override async Task<IReadOnlyList<FreeGiftPromotionOffer>> GetPromotionOffers(IPriceCalculationData<DancingGoatPriceCalculationRequest, DancingGoatPriceCalculationResult> calculationData, CancellationToken cancellationToken)
    {
        var scopeItems = calculationData.Result.Items
            .Where(item => DancingGoatFreeGiftPromotionRuleUtils.IsInScope(Properties, item.ProductData))
            .ToList();

        var rewardCount = GetRewardCount(scopeItems);
        if (rewardCount == 0 || Properties.GiftQuantityPerReward <= 0)
        {
            return [];
        }

        var giftProducts = await productRepository.GetProductsByGuids(Properties.FreeGifts.Select(product => product.Identifier), cancellationToken);
        var giftProductIdentifiers = giftProducts
            .SelectMany(giftProduct => DancingGoatFreeGiftPromotionRuleUtils.GetGiftProductIdentifiers(giftProduct, productVariantsExtractor))
            .ToList();
        if (giftProductIdentifiers.Count == 0)
        {
            return [];
        }

        return [.. DancingGoatFreeGiftPromotionRuleUtils.GetTriggerItemsByReward(Properties, scopeItems, rewardCount)
            .Select(triggerItems => new FreeGiftPromotionOffer
            {
                ClaimableProducts = giftProductIdentifiers,
                ClaimableQuantity = Properties.GiftQuantityPerReward,
                PromotionTriggerItems = triggerItems
            })];
    }
}
