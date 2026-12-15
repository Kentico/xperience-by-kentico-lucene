using System.Linq;

namespace DancingGoat.Models;

/// <summary>
/// A free gift product or variant in the cart, with its quantity summed over all promotions it was claimed from.
/// </summary>
/// <param name="Name">Name of the gift product, with the variant the customer picked.</param>
/// <param name="ImageUrl">Image of the gift product.</param>
/// <param name="DetailUrl">Page of the gift product.</param>
/// <param name="Quantity">Amount of the gift, summed over all promotions.</param>
public record ShoppingCartClaimedFreeGiftViewModel(
    string Name,
    string ImageUrl,
    string DetailUrl,
    decimal Quantity)
{
    /// <summary>
    /// Creates the claimed gift of a gift product or variant.
    /// </summary>
    /// <param name="product">Gift product.</param>
    /// <param name="productName">Name of the gift product, with the variant the customer picked.</param>
    /// <param name="detailUrl">Page of the gift product.</param>
    /// <param name="quantity">Amount of the gift, summed over all promotions.</param>
    public static ShoppingCartClaimedFreeGiftViewModel GetViewModel(
        IProductFields product,
        string productName,
        string detailUrl,
        decimal quantity)
    {
        return new ShoppingCartClaimedFreeGiftViewModel(
            productName,
            product.ProductFieldImage.FirstOrDefault()?.ImageFile.Url,
            detailUrl,
            quantity);
    }
}
