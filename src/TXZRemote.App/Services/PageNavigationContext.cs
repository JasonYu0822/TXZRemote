using TXZRemote.Core.Domain;

namespace TXZRemote.App.Services;

public sealed record PageNavigationContext(
    AppSession Session,
    SectionId Section);
