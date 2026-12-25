using Entities;
using UseCases.Abstractions;
using UseCases.OutputPorts.Repositories;
using Utilities;

namespace UseCases.UseCases.Excuses;

/// <param name="MemberUserId">The member whose excuses to read; every excuse when null.</param>
public sealed record ReadExcusesQuery(string? MemberUserId = null) : IQuery<List<ClubMemberExcuse>>;

/// <summary>One excuse with its member.</summary>
public sealed record ReadExcuseQuery(Guid ExcuseId) : IQuery<Result<ClubMemberExcuse>>;

public sealed class ReadExcusesHandler(IExcusesRepository excuses)
    : MediatR.IRequestHandler<ReadExcusesQuery, List<ClubMemberExcuse>>,
      MediatR.IRequestHandler<ReadExcuseQuery, Result<ClubMemberExcuse>>
{
    public async Task<Result<ClubMemberExcuse>> Handle(ReadExcuseQuery request, CancellationToken cancellationToken)
    {
        var excuse = await excuses.ReadExcuseAsync(request.ExcuseId, cancellationToken).ConfigureAwait(false);
        return excuse is not null ? excuse : RemoveExcuseHandler.NotFound;
    }

    public Task<List<ClubMemberExcuse>> Handle(ReadExcusesQuery request, CancellationToken cancellationToken) =>
        request.MemberUserId is null
            ? excuses.ReadExcusesAsync(cancellationToken)
            : excuses.ReadExcusesByMemberUserIdAsync(request.MemberUserId, cancellationToken);
}
