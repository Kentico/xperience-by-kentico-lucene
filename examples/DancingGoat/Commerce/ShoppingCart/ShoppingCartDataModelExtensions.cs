using System.Linq;
using System.Text.Json;

using CMS.Commerce;

using DancingGoat.Commerce;

namespace DancingGoat.Helpers;

internal static class ShoppingCartDataModelExtensions
{
    /// <summary>
    /// Deserializes the shopping cart data model from the shopping cart object.
    /// </summary>
    public static ShoppingCartDataModel GetShoppingCartDataModel(this ShoppingCartInfo shoppingCart)
    {
        return (string.IsNullOrEmpty(shoppingCart?.ShoppingCartData) ? null : JsonSerializer.Deserialize<ShoppingCartDataModel>(shoppingCart.ShoppingCartData))
            ?? new ShoppingCartDataModel();
    }


    /// <summary>
    /// Serializes the shopping cart data model in the shopping cart object.
    /// </summary>
    public static void StoreShoppingCartDataModel(this ShoppingCartInfo shoppingCart, ShoppingCartDataModel shoppingCartData)
    {
        shoppingCart.ShoppingCartData = JsonSerializer.Serialize(shoppingCartData);
    }


    /// <summary>
    /// Claims a single gift.
    /// </summary>
    public static void ClaimFreeGift(this ShoppingCartDataModel shoppingCartData, int promotionId, ProductVariantIdentifier productIdentifier)
    {
        shoppingCartData.FreeGiftClaims.Add(new ShoppingCartFreeGiftClaim
        {
            PromotionId = promotionId,
            ProductIdentifier = productIdentifier
        });
    }


    /// <summary>
    /// Claims gifts in the given quantity.
    /// </summary>
    public static void ClaimFreeGift(this ShoppingCartDataModel shoppingCartData, int promotionId, ProductVariantIdentifier productIdentifier, int quantity)
    {
        shoppingCartData.FreeGiftClaims.AddRange(Enumerable.Range(0, quantity).Select(_ => new ShoppingCartFreeGiftClaim
        {
            PromotionId = promotionId,
            ProductIdentifier = productIdentifier
        }));
    }


    /// <summary>
    /// Changes the claimed variant of a free gift.
    /// </summary>
    public static void ChangeClaimedFreeGiftVariant(this ShoppingCartDataModel shoppingCartData, int promotionId, ProductVariantIdentifier currentProductIdentifier, ProductVariantIdentifier newProductIdentifier)
    {
        foreach (var freeGiftClaim in shoppingCartData.FreeGiftClaims.Where(freeGiftClaim => freeGiftClaim.PromotionId == promotionId && freeGiftClaim.ProductIdentifier == currentProductIdentifier))
        {
            freeGiftClaim.ProductIdentifier = newProductIdentifier;
        }
    }


    /// <summary>
    /// Declines a promotion. The gifts of a declined automatic promotion are not claimed automatically.
    /// </summary>
    public static void DeclineFreeGiftPromotion(this ShoppingCartDataModel shoppingCartData, int promotionId)
    {
        if (!shoppingCartData.DeclinedFreeGiftPromotions.Contains(promotionId))
        {
            shoppingCartData.DeclinedFreeGiftPromotions.Add(promotionId);
        }
    }
}
