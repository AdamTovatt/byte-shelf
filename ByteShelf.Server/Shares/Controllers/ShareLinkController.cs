using ByteShelf.Server.Links.Services;
using ByteShelf.Server.Shared.Errors;
using ByteShelf.Server.Shared.StaticFiles;
using ByteShelf.Server.Shares.Models;
using ByteShelf.Server.Shares.Services;
using ByteShelf.Server.Storage.Controllers;
using ByteShelfCommon;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ByteShelf.Server.Shares.Controllers
{
    /// <summary>
    /// A share link from <see cref="ShelfSharesController.CreateShareLink"/>, opened without a token: the web UI's
    /// share page for a link that opens as a page, which reads through <see cref="SharesController"/>, or the
    /// file's contents for one that opens as the file.
    /// </summary>
    [ApiController]
    [Route(ShareLinks.Route)]
    [AllowAnonymous]
    public class ShareLinkController : ControllerBase
    {
        /// <summary>What the holder of a link that opens as a page is told when the server has no web UI to show it.</summary>
        public const string NoPage = "This link opens as a page, and this server has no web UI to show it.";

        private readonly ShareLinks _shareLinks;
        private readonly SharedEntries _sharedEntries;
        private readonly IWebHostEnvironment _environment;

        public ShareLinkController(ShareLinks shareLinks, SharedEntries sharedEntries, IWebHostEnvironment environment)
        {
            _shareLinks = shareLinks;
            _sharedEntries = sharedEntries;
            _environment = environment;
        }

        /// <summary>
        /// For a link that opens as the file, streams it as <see cref="FileContentResponse"/> describes while its
        /// maker may still read the shelf: 404 once it has run out or been revoked, while its file is in the
        /// trash, or when its maker is gone or no longer has access; 409 while the file is encrypted. For one that
        /// opens as a page, the web UI's page, which tells whether the link still works, or a 404 saying so on a
        /// server that has no web UI. A code that names no link is a 404 too, with the page for a browser, which
        /// tells its holder so, and an error to anything else.
        /// </summary>
        [HttpGet("{code}")]
        [HttpHead("{code}")]
        [ProducesResponseType(typeof(FileStreamResult), 200)]
        [ProducesResponseType(206)]
        [ProducesResponseType(typeof(ErrorResponse), 404)]
        [ProducesResponseType(typeof(ErrorResponse), 409)]
        public async Task<IActionResult> Open(string code, [FromQuery] bool download = false)
        {
            FoundLink<ShareLinkTarget>? found = await _shareLinks.FindAsync(code);
            if (found is { Target: FileShareTarget { Opens: ShareOpens.File } target })
            {
                OpenedFileShare share = await _sharedEntries.OpenAsync(found, target);
                SharedEntries.ReachedFile reached = await _sharedEntries.FileAsync(share, path: null, id: null);
                return FileContentResponse.Send(this, await _sharedEntries.OpenContentAsync(reached), download);
            }

            // The page holds nothing of the link's: it learns what the link shares, if anything, from the API.
            if ((found != null || AcceptsPage())
                && await StaticFileCachePolicy.TrySendPageAsync(Response, _environment, found == null ? StatusCodes.Status404NotFound : StatusCodes.Status200OK))
            {
                return new EmptyResult();
            }

            throw new NotFoundException(found == null ? SharedEntries.NotValid : NoPage);
        }

        /// <summary>Whether the request is a browser's navigation, which takes a page.</summary>
        private bool AcceptsPage()
        {
            return Request.GetTypedHeaders().Accept.Any(type => type.MediaType.Equals("text/html", StringComparison.OrdinalIgnoreCase));
        }
    }
}
