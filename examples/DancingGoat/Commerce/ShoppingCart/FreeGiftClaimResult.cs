namespace DancingGoat.Commerce;

/// <summary>
/// Outcome of a customer's claim of a free gift.
/// </summary>
public enum FreeGiftClaimResult
{
    /// <summary>
    /// The free gift was claimed.
    /// </summary>
    Claimed,


    /// <summary>
    /// Nothing was claimed: the promotion does not offer the gift or its variant.
    /// </summary>
    NotClaimable,


    /// <summary>
    /// Nothing was claimed: the gift product has variants and the customer did not pick any.
    /// </summary>
    VariantNotSelected
}
