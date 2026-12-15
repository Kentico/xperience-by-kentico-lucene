using System.Collections.Generic;
using System.Linq;

using CMS.ContentEngine;

namespace DancingGoat.Models;

/// <summary>
/// One free gift a promotion offers in the cart, which the customer can claim in the gift picker.
/// </summary>
/// <remarks>
/// A gift costs nothing; the cart shows the catalog price crossed out, next to "Free".
/// </remarks>
/// <param name="ContentItemId">Content item identifier of the gift product.</param>
/// <param name="Name">Name of the gift product, without a variant.</param>
/// <param name="ImageUrl">Image of the gift product.</param>
/// <param name="DetailUrl">Page of the gift product.</param>
/// <param name="Variants">Variants the customer can pick, empty for a product without variants.</param>
/// <param name="Sku">SKU code of the gift product without a variant, <c>null</c> when the product has none.</param>
/// <param name="UnitPrice">Catalog price of the gift product, shown crossed out next to "Free".</param>
public record ShoppingCartClaimableFreeGiftViewModel(
    int ContentItemId,
    string Name,
    string ImageUrl,
    string DetailUrl,
    IReadOnlyList<ShoppingCartFreeGiftVariantViewModel> Variants,
    string Sku,
    decimal UnitPrice)
{
    /// <summary>
    /// Indicates whether the customer picks a variant when claiming the gift.
    /// </summary>
    public bool HasVariants => Variants.Count > 0;


    /// <summary>
    /// Creates the claimable gift of a gift product with the variants the offer lets the customer pick.
    /// </summary>
    /// <param name="product">Gift product.</param>
    /// <param name="detailUrl">Page of the gift product.</param>
    /// <param name="variantIds">Variants the offer lets the customer pick, empty for a product without variants.</param>
    /// <param name="variantNames">Names of all the variants of the product, by variant identifier.</param>
    /// <param name="variantSkus">SKU codes of all the variants of the product, by variant identifier.</param>
    public static ShoppingCartClaimableFreeGiftViewModel GetViewModel(
        IProductFields product,
        string detailUrl,
        IEnumerable<int> variantIds,
        IDictionary<int, string> variantNames,
        IDictionary<int, string> variantSkus)
    {
        List<ShoppingCartFreeGiftVariantViewModel> variants = [.. variantIds
            .Where(variantNames.ContainsKey)
            .Select(variantId =>
            {
                variantSkus.TryGetValue(variantId, out var variantSku);

                return new ShoppingCartFreeGiftVariantViewModel(variantId, variantNames[variantId], variantSku);
            })];

        return new ShoppingCartClaimableFreeGiftViewModel(
            (product as IContentItemFieldsSource).SystemFields.ContentItemID,
            product.ProductFieldName,
            product.ProductFieldImage.FirstOrDefault()?.ImageFile.Url,
            detailUrl,
            variants,
            (product as IProductSKU)?.ProductSKUCode,
            product.ProductFieldPrice);
    }
}
