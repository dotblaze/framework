using System.ComponentModel.DataAnnotations;
using DotBlaze;

namespace Consumer.Models;

public sealed class Product : Model<Product>
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [Fillable, MaxLength(120)] public string Name { get; set; } = "";
    [Fillable] public decimal Price { get; set; }
    [Fillable] public int? Stock { get; set; }
    [Fillable] public bool IsActive { get; set; }
    [Fillable] public DateOnly? AvailableOn { get; set; }
    [Fillable, Hidden] public string Secret { get; set; } = "server-owned";
}

public sealed class User : Model<User>, IAuthenticatable
{
    public long Id { get; set; }
    public string Password { get; set; } = "";
}

public sealed class ProductPolicy : Policy<Product>
{
    public bool ViewAny(User user) => true;
    public bool Create(User user) => true;
    public bool View(User user, Product product) => true;
    public bool Update(User user, Product product) => true;
    public bool Delete(User user, Product product) => true;
}
