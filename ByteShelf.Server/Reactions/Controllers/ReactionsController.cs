using ByteShelf.Server.Access.Controllers;
using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Reactions.Services;
using ByteShelfCommon;
using Microsoft.AspNetCore.Mvc;

namespace ByteShelf.Server.Reactions.Controllers
{
    /// <summary>
    /// Reactions to a shelf's files: giving and taking back the caller's own, and who gave which. Any access to the
    /// shelf allows both, read-only included; a replica refuses giving, as it refuses every write.
    /// </summary>
    [ApiController]
    [Route(ShelfRoute)]
    public class ReactionsController : ShelfControllerBase
    {
        private readonly FileReactionService _reactions;

        public ReactionsController(FileReactionService reactions)
        {
            _reactions = reactions;
        }

        /// <summary>
        /// Gives or takes back the caller's own reactions to files, as the body (<see cref="SetReactionsRequest"/>) lists
        /// them, each on its own in order; one given already, or not given, is done. Answers one result per file, in
        /// order, each with the file's reactions or refused with its code; nothing is undone. 400 for a request
        /// <see cref="SetReactionsRequest.Normalize"/> refuses, before anything changes. Moves no <c>updatedAt</c>.
        /// </summary>
        [HttpPut("files/reactions")]
        [ShelfAccess(ShelfOperation.Read)]
        [ProducesResponseType(typeof(IReadOnlyList<ReactionResult>), 200)]
        [ProducesResponseType(typeof(ErrorResponse), 400)]
        public async Task<IActionResult> SetReactions([FromBody] SetReactionsRequest request, CancellationToken cancellationToken)
        {
            return Ok(await _reactions.SetAllAsync(Access, request, cancellationToken));
        }

        /// <summary>A file's reactions with who gave each, by kind, then oldest first; a key's name only to an admin.</summary>
        [HttpGet("files/reactions")]
        [ShelfAccess(ShelfOperation.Read)]
        [ProducesResponseType(typeof(IReadOnlyList<GivenReaction>), 200)]
        [ProducesResponseType(typeof(ErrorResponse), 404)]
        public async Task<IActionResult> GetReactions([FromQuery] string? path, [FromQuery] Guid? id)
        {
            return Ok(await _reactions.GetAsync(Access, EntryReference.From(path, id)));
        }
    }
}
