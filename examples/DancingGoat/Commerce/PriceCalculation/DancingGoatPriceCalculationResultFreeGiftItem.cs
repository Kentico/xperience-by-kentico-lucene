using CMS.Commerce;

namespace DancingGoat.Commerce;

/// <summary>
/// Custom calculation result free gift item with identifier specifying unique product based on identifier and variant identifier.
/// </summary>
/// <remarks>
/// Uses the same product identifier and product data types as <see cref="DancingGoatPriceCalculationResultItem"/>,
/// because the price calculation loads the product data of the gifts with the same product data retriever.
/// </remarks>
public sealed class DancingGoatPriceCalculationResultFreeGiftItem : PriceCalculationResultFreeGiftItemBase<ProductVariantIdentifier, DancingGoatProductData>
{
}
