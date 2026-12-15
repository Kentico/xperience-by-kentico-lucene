using CMS.Commerce;

namespace DancingGoat.Commerce;

/// <summary>
/// Custom calculation request free gift item with identifier specifying unique product based on identifier and variant identifier.
/// </summary>
public record DancingGoatPriceCalculationRequestFreeGiftItem : PriceCalculationRequestFreeGiftItemBase<ProductVariantIdentifier>;
