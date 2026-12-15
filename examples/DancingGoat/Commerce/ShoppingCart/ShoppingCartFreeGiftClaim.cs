namespace DancingGoat.Commerce;

/// <summary>
/// One claimed free gift, stored in <see cref="ShoppingCartDataModel.FreeGiftClaims"/>.
/// </summary>
public sealed class ShoppingCartFreeGiftClaim
{
    /// <summary>
    /// ID of the promotion that offers the gift.
    /// </summary>
    public int PromotionId { get; set; }


    /// <summary>
    /// Claimed gift product or its variant.
    /// </summary>
    public ProductVariantIdentifier ProductIdentifier { get; set; }
}
