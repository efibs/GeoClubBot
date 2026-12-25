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
    internal static readonly Error NotFound = Error.NotFound("excuse.not_found", "That excuse no longer exists.");

    public async Task<Result<ClubMemberExcuse>> Handle(RemoveExcuseCommand request, CancellationToken cancellationToken)
    {
        var excuse = await excuses.ReadForUpdateByIdAsync(request.ExcuseId, cancellationToken).ConfigureAwait(false);

        if (excuse is null)
        {
            return NotFound;
        }

        excuses.DeleteExcuse(excuse);
        return excuse;
    }
}
