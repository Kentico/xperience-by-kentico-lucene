namespace DancingGoat.Models;

/// <summary>
/// One variant of a free gift the customer can pick.
/// </summary>
/// <param name="VariantId">Variant identifier.</param>
/// <param name="Name">Name of the variant, for example a size.</param>
/// <param name="Sku">SKU code of the variant.</param>
public record ShoppingCartFreeGiftVariantViewModel(int VariantId, string Name, string Sku);
