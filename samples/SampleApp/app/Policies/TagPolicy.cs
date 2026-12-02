using SampleApp.Models;

namespace SampleApp.Policies;

public class TagPolicy : Policy<Tag>
{
    public bool ViewAny(User user) => user.EmailVerifiedAt is not null;
    public bool Create(User user) => user.EmailVerifiedAt is not null;
    public bool View(User user, Tag tag) => tag.UserId == user.Id;
    public bool Update(User user, Tag tag) => tag.UserId == user.Id;
    public bool Delete(User user, Tag tag) => tag.UserId == user.Id;
}
