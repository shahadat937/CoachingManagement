namespace Coaching.Identity.Domain;

public sealed class UserAdministrationState
{
    public static readonly Guid SingletonId = Guid.Parse("1de00000-0000-4000-8000-000000000001");
    public Guid Id { get; set; } = SingletonId;
    public int Revision { get; set; }
}
