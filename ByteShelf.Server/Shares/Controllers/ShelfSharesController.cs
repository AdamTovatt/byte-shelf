using ByteShelf.Server.Access.Controllers;
using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Replication.Controllers;
using ByteShelf.Server.Shares.Services;
using ByteShelfCommon;
using Microsoft.AspNetCore.Mvc;

namespace ByteShelf.Server.Shares.Controllers
{
    /// <summary>Making a shelf's share links, which <c>/s/{code}</c> and <c>/api/shares/{code}</c> answer.</summary>
    [ApiController]
    [Route(ShelfRoute)]
    public class ShelfSharesController : ShelfControllerBase
    {
        private readonly SharedEntries _sharedEntries;

        public ShelfSharesController(SharedEntries sharedEntries)
        {
            _sharedEntries = sharedEntries;
        }

        /// <summary>
        /// A link that shares a file or a folder without a token for <c>expiresInMinutes</c> (24 hours by
        /// default, at most 7 days), until it is revoked (<c>LinksController</c>). A file's link opens as
        /// <c>opens</c>: the file itself by default, or a page showing it; a folder's always as a page, where its
        /// holder browses what is under it. It reads with the caller's access, checked again each time it is
        /// used. Making one is a read (and on a replica, a link of the replica's own); 400 for a lifetime
        /// outside those bounds or a folder's link asked to open as a file, 409 for an encrypted file or a
        /// folder that is or is inside an encrypted one.
        /// </summary>
        [HttpPost("share-link")]
        [ShelfAccess(ShelfOperation.Read)]
        [AllowedOnReplica]
        [ProducesResponseType(typeof(ShareLink), 200)]
        [ProducesResponseType(typeof(ErrorResponse), 400)]
        [ProducesResponseType(typeof(ErrorResponse), 404)]
        [ProducesResponseType(typeof(ErrorResponse), 409)]
        public async Task<IActionResult> CreateShareLink([FromQuery] string? path, [FromQuery] Guid? id, [FromQuery] ShareOpens? opens, [FromQuery] int? expiresInMinutes)
        {
            TimeSpan? lifetime = expiresInMinutes is int minutes ? TimeSpan.FromMinutes(minutes) : null;
            return Ok(await _sharedEntries.CreateLinkAsync(Access, EntryReference.From(path, id), opens, lifetime));
        }
    }
}
