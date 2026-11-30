using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Shared.Errors;
using ByteShelf.Server.Storage.Models;
using ByteShelf.Server.Storage.Repositories;
using ByteShelfCommon;

namespace ByteShelf.Server.Storage.Services
{
    /// <inheritdoc />
    public class LinkService : ILinkService
    {
        private readonly ILinkRepository _linkRepository;
        private readonly TimeProvider _timeProvider;

        public LinkService(ILinkRepository linkRepository, TimeProvider timeProvider)
        {
            _linkRepository = linkRepository;
            _timeProvider = timeProvider;
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<ShelfLink>> ListAsync(ShelfAccess access)
        {
            IReadOnlyList<ListedLinkRecord> listed = await _linkRepository.GetLiveForShelfAsync(access.Shelf.Id, VisibleMaker(access), _timeProvider.GetUtcNow());
            return listed.Select(each => ToShelfLink(each, access.Caller.Reference)).ToList();
        }

        /// <inheritdoc />
        public async Task RevokeAsync(ShelfAccess access, Guid linkId)
        {
            if (!await _linkRepository.DeleteAsync(access.Shelf.Id, linkId, VisibleMaker(access)))
            {
                throw new NotFoundException($"There is no link {linkId:D} on the shelf '{access.Shelf.Name}' that you may revoke.");
            }
        }

        /// <summary>Whose links the caller sees: everyone's (null) when it may write on the shelf, else its own. The one place the rule lives.</summary>
        private static ShelfCallerReference? VisibleMaker(ShelfAccess access)
        {
            return access.Allows(ShelfOperation.Write) ? null : access.Caller.Reference;
        }

        private static ShelfLink ToShelfLink(ListedLinkRecord listed, ShelfCallerReference caller)
        {
            LinkRecord link = listed.Link;
            LinkMaker maker = new LinkMaker
            {
                Kind = link.CreatedBy.Kind == ShelfCallerKind.Key ? LinkMakerKind.Key : LinkMakerKind.User,
                Id = link.CreatedBy.Id,
                Name = listed.MakerName,
                IsCaller = link.CreatedBy == caller,
            };

            // What tells the kinds apart: a share link's file or folder as it is now (no path while it is in
            // the trash, where its link does not reach it), or an upload link's place.
            return link.Target switch
            {
                FileShareTarget file => Listed(link, maker, path: listed.LiveEntryPath, entry: file.Entry, opens: file.Opens, fileId: file.FileId),
                FolderShareTarget folder => Listed(link, maker, path: listed.LiveEntryPath, entry: folder.Entry, opens: folder.Opens, directoryId: folder.DirectoryId),
                UploadLinkTarget upload => Listed(link, maker, path: upload.Path, overwrite: upload.Overwrite, description: upload.Description),
                _ => throw new InvalidOperationException($"No listing is defined for a {link.Target.Kind} link."),
            };
        }

        /// <summary>A link as it is listed, with what its kind tells of it; what another kind tells is left unset.</summary>
        private static ShelfLink Listed(
            LinkRecord link,
            LinkMaker maker,
            string? path,
            SharedEntryKind? entry = null,
            ShareOpens? opens = null,
            Guid? fileId = null,
            Guid? directoryId = null,
            bool overwrite = false,
            string? description = null)
        {
            return new ShelfLink
            {
                Id = link.Id,
                Kind = link.Target.Kind,
                Entry = entry,
                Opens = opens,
                Path = path,
                FileId = fileId,
                DirectoryId = directoryId,
                Overwrite = overwrite,
                Description = description,
                CreatedBy = maker,
                CreatedAt = link.CreatedAt,
                ExpiresAt = link.ExpiresAt,
            };
        }
    }
}
