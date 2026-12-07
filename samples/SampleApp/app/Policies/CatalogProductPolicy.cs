using SampleApp.Models;

namespace SampleApp.Policies;

/// <summary>Verified users manage their own demo catalog (Panel → Showcase).</summary>
public class CatalogProductPolicy : Policy<CatalogProduct>
{
    public bool ViewAny(User user) => user.EmailVerifiedAt is not null;
    public bool Create(User user) => user.EmailVerifiedAt is not null;
    public bool View(User user, CatalogProduct product) => product.UserId == user.Id;
    public bool Update(User user, CatalogProduct product) => product.UserId == user.Id;
    public bool Delete(User user, CatalogProduct product) => product.UserId == user.Id;
}
