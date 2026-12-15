using System.Collections.Generic;

using CMS.Commerce;

namespace DancingGoat.Commerce;

/// <summary>
/// Data of the shopping cart.
/// The cart stores the data as JSON in <see cref="ShoppingCartInfo.ShoppingCartData"/>, see <see cref="Helpers.ShoppingCartDataModelExtensions"/>.
/// </summary>
public sealed class ShoppingCartDataModel
{
    /// <summary>
    /// Products in the cart.
    /// </summary>
    public List<ShoppingCartDataItem> Items { get; init; } = [];


    /// <summary>
    /// Coupon codes the customer entered.
    /// </summary>
    public List<string> CouponCodes { get; init; } = [];


    /// <summary>
    /// Individual claimed free gifts in claimed order.
    /// </summary>
    public List<ShoppingCartFreeGiftClaim> FreeGiftClaims { get; init; } = [];


    /// <summary>
    /// IDs of the free gift promotions the customer declined by removing their gift.
    /// Gifts of declined automatic promotions are not claimed automatically.
    /// A promotion stops being declined when the customer claims its gift again, or when the cart no longer applies for the promotion.
    /// </summary>
    public List<int> DeclinedFreeGiftPromotions { get; init; } = [];
}
