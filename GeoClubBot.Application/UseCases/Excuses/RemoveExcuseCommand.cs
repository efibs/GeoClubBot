using Entities;
using UseCases.Abstractions;
using UseCases.OutputPorts.Repositories;
using Utilities;

namespace UseCases.UseCases.Excuses;

/// <summary>Deletes an excuse and returns what was deleted, its member included.</summary>
public sealed record RemoveExcuseCommand(Guid ExcuseId) : ICommand<Result<ClubMemberExcuse>>;

public sealed class RemoveExcuseHandler(IExcusesRepository excuses)
    : MediatR.IRequestHandler<RemoveExcuseCommand, Result<ClubMemberExcuse>>
{
    public async Task<Result<ClubMemberExcuse>> Handle(RemoveExcuseCommand request, CancellationToken cancellationToken)
    {
        var excuse = await excuses.ReadForUpdateByIdAsync(request.ExcuseId, cancellationToken).ConfigureAwait(false);

        if (excuse is null)
        {
            return Error.NotFound("excuse.not_found", "That excuse no longer exists.");
        }

        excuses.DeleteExcuse(excuse);
        return excuse;
    }
}
