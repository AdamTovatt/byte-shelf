using ByteShelf.Server.Derived.Controllers;
using ByteShelf.Server.Derived.Services;
using ByteShelf.Server.Plugins.Models;
using ByteShelf.Server.Plugins.Services;
using ByteShelf.Server.Shares.Models;
using ByteShelf.Server.Shares.Services;
using ByteShelf.Server.Storage.Controllers;
using ByteShelf.Server.Storage.Models;
using ByteShelfCommon;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ByteShelf.Server.Shares.Controllers
{
    /// <summary>
    /// What the share page of a link that opens as a page reads, without a token: what the link shares, the
    /// contents and derived files of the files it reaches, and for a folder, what is under it by path. Every read
    /// opens the link again (<see cref="SharedEntries.OpenPageAsync"/>), so one revoked, run out, whose maker lost
    /// access or whose file or folder went to the trash answers 404 from then on, and one encrypted since 409. A
    /// link that opens as the file reads none of this: it is its file's contents alone.
    /// </summary>
    [ApiController]
    [Route(Route)]
    [AllowAnonymous]
    public class SharesController : ControllerBase
    {
        internal const string Route = "api/shares/{code}";

        private readonly SharedEntries _sharedEntries;
        private readonly IDerivedFileService _derivedFiles;
        private readonly IPluginCatalog _plugins;

        public SharesController(SharedEntries sharedEntries, IDerivedFileService derivedFiles, IPluginCatalog plugins)
        {
            _sharedEntries = sharedEntries;
            _derivedFiles = derivedFiles;
            _plugins = plugins;
        }

        /// <summary>What the link shares: a file with its record, or a folder, whose listing is read by path; and when it runs out.</summary>
        [HttpGet]
        [ProducesResponseType(typeof(Share), 200)]
        [ProducesResponseType(typeof(ErrorResponse), 404)]
        [ProducesResponseType(typeof(ErrorResponse), 409)]
        public async Task<IActionResult> Get(string code)
        {
            return Ok(_sharedEntries.Describe(await _sharedEntries.OpenPageAsync(code)));
        }

        /// <summary>
        /// A folder under a folder link: its folders, each with how many entries it holds, and its files, leaving
        /// out every encrypted one. <c>path</c> is below the shared folder, which it is without one. 404 for a
        /// file link, and for a path the link does not reach.
        /// </summary>
        [HttpGet("entries")]
        [ProducesResponseType(typeof(SharedFolderListing), 200)]
        [ProducesResponseType(typeof(ErrorResponse), 400)]
        [ProducesResponseType(typeof(ErrorResponse), 404)]
        [ProducesResponseType(typeof(ErrorResponse), 409)]
        public async Task<IActionResult> List(string code, [FromQuery] string? path)
        {
            return Ok(await _sharedEntries.ListAsync(await _sharedEntries.OpenPageAsync(code), path));
        }

        /// <summary>
        /// Streams a file the link reaches, as <c>GET content</c> of a shelf does, <c>download=true</c> too: by
        /// <c>path</c> below the shared folder or by <c>id</c>, or for a file link by neither. 404 for a file the
        /// link does not reach, an encrypted one among them.
        /// </summary>
        [HttpGet("content")]
        [HttpHead("content")]
        [ProducesResponseType(typeof(FileStreamResult), 200)]
        [ProducesResponseType(206)]
        [ProducesResponseType(typeof(ErrorResponse), 400)]
        [ProducesResponseType(typeof(ErrorResponse), 404)]
        [ProducesResponseType(typeof(ErrorResponse), 409)]
        public async Task<IActionResult> GetContent(string code, [FromQuery] string? path, [FromQuery] Guid? id, [FromQuery] bool download = false)
        {
            OpenedShare share = await _sharedEntries.OpenPageAsync(code);
            (FileRecord file, _) = await _sharedEntries.FileAsync(share, path, id);
            return FileContentResponse.Send(this, await _sharedEntries.OpenContentAsync(share, file), download);
        }

        /// <summary>
        /// What a plugin made of a file the link reaches, named as for <c>content</c>, as <c>GET files/derived</c>
        /// serves it: one that is missing is made as it is asked for, but a <c>stream</c>, and counts in the shelf's
        /// quota as any does.
        /// </summary>
        [HttpGet("derived")]
        [HttpHead("derived")]
        [ProducesResponseType(typeof(FileStreamResult), 200)]
        [ProducesResponseType(206)]
        [ProducesResponseType(typeof(ErrorResponse), 400)]
        [ProducesResponseType(typeof(ErrorResponse), 404)]
        [ProducesResponseType(typeof(ErrorResponse), 409)]
        [ProducesResponseType(typeof(ErrorResponse), 503)]
        public async Task<IActionResult> GetDerived(string code, [FromQuery] string? path, [FromQuery] Guid? id, [FromQuery, BindRequired] DerivedKind kind, CancellationToken cancellationToken)
        {
            OpenedShare share = await _sharedEntries.OpenPageAsync(code);
            (FileRecord file, _) = await _sharedEntries.FileAsync(share, path, id);
            return DerivedFileResponse.Send(this, await _derivedFiles.GetAsync(share.Access.Shelf, EntryReference.ForId(file.Id), kind, cancellationToken));
        }

        /// <summary>
        /// Where the plugins' parts in the web UI are, for the page's viewers: their modules and stylesheets alone,
        /// which are served without sign-in at addresses that name no version, unlike <c>GET /api/plugins</c>.
        /// </summary>
        [HttpGet("plugins")]
        [ProducesResponseType(typeof(PluginModules), 200)]
        [ProducesResponseType(typeof(ErrorResponse), 404)]
        [ProducesResponseType(typeof(ErrorResponse), 409)]
        public async Task<IActionResult> GetPlugins(string code)
        {
            await _sharedEntries.OpenPageAsync(code);
            return Ok(PluginModules.Of(_plugins.Loaded));
        }
    }
}
