using SampleApp.Models;

namespace SampleApp.Policies;

public class SchemaDemoPolicy : Policy<SchemaDemo>
{
    public bool ViewAny(User user) => user.EmailVerifiedAt is not null;
    public bool Create(User user) => user.EmailVerifiedAt is not null;
    public bool View(User user, SchemaDemo demo) => demo.UserId == user.Id;
    public bool Update(User user, SchemaDemo demo) => demo.UserId == user.Id;
    public bool Delete(User user, SchemaDemo demo) => demo.UserId == user.Id;
}
