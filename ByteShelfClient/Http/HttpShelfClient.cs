using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ByteShelfCommon;
using ByteShelfCommon.Serialization;

namespace ByteShelfClient.Http
{
    /// <summary><see cref="IShelfClient"/> over HTTP, for <see cref="ByteShelfHttpClient.Shelf"/>.</summary>
    internal sealed class HttpShelfClient : IShelfClient
    {
        /// <summary>How many times in a row an interrupted chunk is resumed before the upload fails.</summary>
        private const int MaxResumes = 3;

        /// <summary>How long aborting a failed upload may hold up reporting the failure.</summary>
        private static readonly TimeSpan AbortTimeout = TimeSpan.FromSeconds(10);

        private readonly ApiConnection _connection;
        private readonly ByteShelfHttpClientOptions _options;
        private readonly string _base;

        public HttpShelfClient(ApiConnection connection, ByteShelfHttpClientOptions options, string name)
        {
            _connection = connection;
            _options = options;
            Name = name;
            _base = "api/shelves/" + Uri.EscapeDataString(name);
        }

        public string Name { get; }

        public Task<ShelfInfo> GetInfoAsync(CancellationToken cancellationToken = default)
        {
            return _connection.SendAsync(HttpMethod.Get, _base, ByteShelfJsonContext.Default.ShelfInfo, cancellationToken);
        }

        public Task<ShelfInfo> UpdateAsync(string name, long? quotaBytes, CancellationToken cancellationToken = default)
        {
            return _connection.SendAsync(
                HttpMethod.Put,
                _base,
                new UpdateShelfRequest { Name = name, QuotaBytes = quotaBytes },
                ByteShelfJsonContext.Default.UpdateShelfRequest,
                ByteShelfJsonContext.Default.ShelfInfo,
                cancellationToken);
        }

        public Task DeleteAsync(CancellationToken cancellationToken = default)
        {
            return _connection.SendAsync(HttpMethod.Delete, _base, cancellationToken);
        }

        public Task<DirectoryListing> ListAsync(EntryReference? directory = null, CancellationToken cancellationToken = default)
        {
            string uri = directory == null ? $"{_base}/entries" : $"{_base}/entries?{directory.ToQuery()}";
            return _connection.SendAsync(HttpMethod.Get, uri, ByteShelfJsonContext.Default.DirectoryListing, cancellationToken);
        }

        public Task<DirectoryTree> ListTreeAsync(TreeQuery? query = null, CancellationToken cancellationToken = default)
        {
            TreeQuery normalized = (query ?? new TreeQuery()).Normalize();
            return _connection.SendAsync(HttpMethod.Get, $"{_base}/tree?{normalized.ToQuery()}", ByteShelfJsonContext.Default.DirectoryTree, cancellationToken);
        }

        public Task<ShelfFile> GetFileAsync(EntryReference file, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(file);
            return _connection.SendAsync(HttpMethod.Get, $"{_base}/files?{file.ToQuery()}", ByteShelfJsonContext.Default.ShelfFile, cancellationToken);
        }

        public Task<FileMetadata> GetFileMetadataAsync(EntryReference file, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(file);
            return _connection.SendAsync(HttpMethod.Get, $"{_base}/files/metadata?{file.ToQuery()}", ByteShelfJsonContext.Default.FileMetadata, cancellationToken);
        }

        public Task<PluginFileDetails> SetPluginDocumentAsync(EntryReference file, string plugin, PluginDocument? document, int? expectedVersion, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(file);
            ArgumentNullException.ThrowIfNull(plugin);
            return _connection.SendAsync(
                HttpMethod.Put,
                $"{_base}/files/plugin-metadata?{file.ToQuery()}&plugin={Uri.EscapeDataString(plugin)}",
                new SetPluginMetadataRequest { Document = document, ExpectedVersion = expectedVersion },
                ByteShelfJsonContext.Default.SetPluginMetadataRequest,
                ByteShelfJsonContext.Default.PluginFileDetails,
                cancellationToken);
        }

        public async Task<ShelfFile> UploadAsync(string path, Stream content, UploadOptions? options = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(content);
            NormalizedUpload upload = NormalizedUpload.Of(path, options);

            await using UploadSource source = await UploadSource.OpenAsync(content, cancellationToken).ConfigureAwait(false);

            return source.SizeBytes <= _options.SingleRequestMaxBytes && upload.Description == null
                ? await PutAsync(upload, source, cancellationToken).ConfigureAwait(false)
                : await UploadInChunksAsync(upload, source, cancellationToken).ConfigureAwait(false);
        }

        public async Task<ShelfFile> SwapContentAsync(ShelfFile file, Stream content, bool encrypted, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(file);
            ArgumentNullException.ThrowIfNull(content);

            await using UploadSource source = await UploadSource.OpenAsync(content, cancellationToken).ConfigureAwait(false);

            return source.SizeBytes <= _options.SingleRequestMaxBytes
                ? await PutSwapAsync(file, source, encrypted, cancellationToken).ConfigureAwait(false)
                : await SwapInChunksAsync(file, source, encrypted, cancellationToken).ConfigureAwait(false);
        }

        public Task<ShelfFile> SetDescriptionAsync(EntryReference file, string? description, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(file);
            return _connection.SendAsync(
                HttpMethod.Put,
                $"{_base}/files/description?{file.ToQuery()}",
                new SetDescriptionRequest { Description = FileDescription.Normalize(description) },
                ByteShelfJsonContext.Default.SetDescriptionRequest,
                ByteShelfJsonContext.Default.ShelfFile,
                cancellationToken);
        }

        public Task<IReadOnlyList<EntryMoveResult>> MoveAsync(MoveEntriesRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            // Checked here so a refused request throws before anything is sent; sent as given, since the
            // server normalizes it the same way.
            _ = request.Normalize();
            return _connection.SendAsync(
                HttpMethod.Post,
                $"{_base}/entries/move",
                request,
                ByteShelfJsonContext.Default.MoveEntriesRequest,
                ByteShelfJsonContext.Default.IReadOnlyListEntryMoveResult,
                cancellationToken);
        }

        public Task<IReadOnlyList<DescriptionResult>> SetDescriptionsAsync(SetDescriptionsRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            // As MoveAsync's; sent as given, so one description for many files goes once.
            _ = request.Normalize();
            return _connection.SendAsync(
                HttpMethod.Put,
                $"{_base}/files/descriptions",
                request,
                ByteShelfJsonContext.Default.SetDescriptionsRequest,
                ByteShelfJsonContext.Default.IReadOnlyListDescriptionResult,
                cancellationToken);
        }

        public Task<IReadOnlyList<ReactionResult>> SetReactionsAsync(SetReactionsRequest request, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);

            // As MoveAsync's; sent as given, so one reaction for many files goes once.
            _ = request.Normalize();
            return _connection.SendAsync(
                HttpMethod.Put,
                $"{_base}/files/reactions",
                request,
                ByteShelfJsonContext.Default.SetReactionsRequest,
                ByteShelfJsonContext.Default.IReadOnlyListReactionResult,
                cancellationToken);
        }

        public Task<IReadOnlyList<GivenReaction>> GetReactionsAsync(EntryReference file, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(file);
            return _connection.SendAsync(HttpMethod.Get, $"{_base}/files/reactions?{file.ToQuery()}", ByteShelfJsonContext.Default.IReadOnlyListGivenReaction, cancellationToken);
        }

        public Task<FileSearchResults> SearchAsync(FileSearch search, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(search);
            return _connection.SendAsync(HttpMethod.Get, $"{_base}/search?{search.Normalize().ToQuery()}", ByteShelfJsonContext.Default.FileSearchResults, cancellationToken);
        }

        public Task<DuplicateSearchResults> FindDuplicatesAsync(DuplicateSearch search, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(search);
            return _connection.SendAsync(HttpMethod.Get, $"{_base}/duplicates?{search.Normalize().ToQuery()}", ByteShelfJsonContext.Default.DuplicateSearchResults, cancellationToken);
        }

        public async Task<ShareLink> CreateShareLinkAsync(EntryReference entry, ShareOpens? opens = null, TimeSpan? lifetime = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(entry);
            int minutes = (int)ShareLink.Lifetime.Normalize(lifetime).TotalMinutes;
            string opensQuery = opens is ShareOpens value ? $"&opens={QueryValue(value)}" : string.Empty;

            ShareLink link = await _connection.SendAsync(
                HttpMethod.Post,
                $"{_base}/share-link?{entry.ToQuery()}{opensQuery}&expiresInMinutes={minutes}",
                ByteShelfJsonContext.Default.ShareLink,
                cancellationToken).ConfigureAwait(false);

            return link with { Url = Absolute(link.Url) };
        }

        public async Task<UploadLink> CreateUploadLinkAsync(string path, UploadLinkOptions? options = null, CancellationToken cancellationToken = default)
        {
            UploadLink link = await _connection.SendAsync(
                HttpMethod.Post,
                $"{_base}/upload-link",
                (options ?? new UploadLinkOptions()).Normalize(path).ToRequest(),
                ByteShelfJsonContext.Default.CreateUploadLinkRequest,
                ByteShelfJsonContext.Default.UploadLink,
                cancellationToken).ConfigureAwait(false);

            return link with { Url = Absolute(link.Url) };
        }

        public Task<IReadOnlyList<ShelfLink>> GetLinksAsync(CancellationToken cancellationToken = default)
        {
            return _connection.SendAsync(HttpMethod.Get, $"{_base}/links", ByteShelfJsonContext.Default.IReadOnlyListShelfLink, cancellationToken);
        }

        public Task RevokeLinkAsync(Guid linkId, CancellationToken cancellationToken = default)
        {
            return _connection.SendAsync(HttpMethod.Delete, $"{_base}/links/{linkId:D}", cancellationToken);
        }

        /// <summary>
        /// A link as the server answered it, made absolute: the server answers a link on its public URL
        /// when it has one, which is kept as it is, or else a path from its own root; relative to the base
        /// address, that stays right for a server behind a path prefix it does not know about.
        /// </summary>
        private string Absolute(string url)
        {
            Uri linkBase = _options.LinkBaseAddress ?? _connection.BaseAddress;
            return new Uri(linkBase, url.TrimStart('/')).AbsoluteUri;
        }

        public Task<Stream> OpenReadAsync(EntryReference file, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(file);
            return OpenContentAsync($"{_base}/content?{file.ToQuery()}", cancellationToken);
        }

        public async Task<ShelfFileRange> OpenReadRangeAsync(EntryReference file, long offset, long? length = null, string? expectedSha256 = null, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(file);
            RangeRequest.Check(offset, length);
            string? expected = expectedSha256 == null ? null : ContentHash.Normalize(expectedSha256);

            // The whole file is asked for without a Range, which an empty file would refuse.
            bool asksForAll = RangeRequest.AsksForAll(offset, length);
            string url = $"{_base}/content?{file.ToQuery()}";
            HttpResponseMessage response = await _connection.SendRawAsync(
                () =>
                {
                    HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, url);

                    // Offsets and lengths count the stored bytes, so a proxy must not compress them. An HttpClient
                    // that decompresses on its own still offers gzip beside this; a whole file it decompressed has no
                    // Content-Length, and is refused below as not ByteShelf's rather than given a wrong length.
                    request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("identity"));
                    if (!asksForAll)
                    {
                        // A length running past what a long holds asks for everything to the end.
                        long? last = length == null || length.Value > long.MaxValue - offset ? null : offset + length.Value - 1;
                        request.Headers.Range = new RangeHeaderValue(offset, last);
                        if (expected != null)
                        {
                            request.Headers.IfRange = new RangeConditionHeaderValue(new EntityTagHeaderValue($"\"{expected}\""));
                        }
                    }

                    return request;
                },
                cancellationToken,
                completion: HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);

            try
            {
                // A failed If-Range answers the whole of the contents the file holds now, under their own ETag; a
                // plain read is compared here alone.
                if (ETagOf(response) is not { } etag || !ContentHash.TryNormalize(etag, out string? sha256))
                {
                    throw NotARange(response, "without a SHA-256 for its ETag");
                }

                if (expected != null && sha256 != expected)
                {
                    throw new ByteShelfException(
                        $"'{file}' has changed: it holds the contents {sha256}, not {expected}.",
                        ErrorCodes.ContentChanged,
                        response.StatusCode);
                }

                (long start, long count, long total) = ReadRange(response, asksForAll);
                if (start != offset || count > length)
                {
                    throw NotARange(response, $"of {count} bytes from {start} when {length?.ToString(CultureInfo.InvariantCulture) ?? "all"} from {offset} were asked for");
                }

                // Only the whole file can be checked against its SHA-256.
                string? check = start == 0 && count == total ? sha256 : null;
                Stream body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                return new ShelfFileRange(new ResponseStream(response, body, check), start, count, total, sha256);
            }
            catch
            {
                response.Dispose();
                throw;
            }
        }

        /// <summary>
        /// The range a successful read answered: a 206's <c>Content-Range</c>, or all of a 200 when the whole
        /// file was asked for.
        /// </summary>
        /// <exception cref="ByteShelfException">The answer is not the range asked for (<see cref="ByteShelfException.InvalidResponse"/>).</exception>
        private static (long Start, long Count, long Total) ReadRange(HttpResponseMessage response, bool asksForAll)
        {
            if (response.StatusCode == HttpStatusCode.PartialContent)
            {
                ContentRangeHeaderValue? range = response.Content.Headers.ContentRange;
                if (range is not { From: long from, To: long to, Length: long total })
                {
                    throw NotARange(response, "without a Content-Range of bytes from, to and of how many");
                }

                return (from, to - from + 1, total);
            }

            if (response.StatusCode == HttpStatusCode.OK && asksForAll)
            {
                long whole = response.Content.Headers.ContentLength ?? throw NotARange(response, "without a Content-Length");
                return (0, whole, whole);
            }

            throw NotARange(response, "to a ranged read");
        }

        private static ByteShelfException NotARange(HttpResponseMessage response, string what)
        {
            return new ByteShelfException(
                $"The server answered {(int)response.StatusCode} {what}, which is not how ByteShelf answers a ranged read.",
                ByteShelfException.InvalidResponse,
                response.StatusCode);
        }

        public Task<Stream> OpenDeletedReadAsync(Guid deletionId, Guid fileId, CancellationToken cancellationToken = default)
        {
            return OpenContentAsync($"{_base}/trash/{deletionId:D}/content?id={fileId:D}", cancellationToken);
        }

        public Task<DerivedFileContent> OpenDerivedAsync(EntryReference file, DerivedKind kind, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(file);
            return OpenDerivedAsync($"{_base}/files/derived?{file.ToQuery()}", kind, cancellationToken);
        }

        public Task<DerivedFileContent> OpenDeletedDerivedAsync(Guid deletionId, Guid fileId, DerivedKind kind, CancellationToken cancellationToken = default)
        {
            return OpenDerivedAsync($"{_base}/trash/{deletionId:D}/derived?id={fileId:D}", kind, cancellationToken);
        }

        private Task<DerivedFileContent> OpenDerivedAsync(string url, DerivedKind kind, CancellationToken cancellationToken)
        {
            // Its ETag is no SHA-256 of these bytes to check them against.
            return OpenAsync(
                $"{url}&kind={QueryValue(kind)}",
                (response, body) => new DerivedFileContent(response.Content.Headers.ContentType?.ToString() ?? ContentTypes.Default, new ResponseStream(response, body, expectedSha256: null)),
                cancellationToken);
        }

        /// <summary>Opens the contents at <paramref name="url"/>, checked against the SHA-256 the server names as they are read.</summary>
        private Task<Stream> OpenContentAsync(string url, CancellationToken cancellationToken)
        {
            return OpenAsync<Stream>(
                url,
                (response, body) => new ResponseStream(response, body, response.StatusCode == HttpStatusCode.OK ? ETagOf(response) : null),
                cancellationToken);
        }

        /// <summary>What <paramref name="open"/> makes of the answer at <paramref name="url"/> and its body, which it is to dispose.</summary>
        private async Task<T> OpenAsync<T>(string url, Func<HttpResponseMessage, Stream, T> open, CancellationToken cancellationToken)
        {
            HttpResponseMessage response = await _connection.SendRawAsync(
                () => new HttpRequestMessage(HttpMethod.Get, url),
                cancellationToken,
                completion: HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);

            try
            {
                return open(response, await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false));
            }
            catch
            {
                response.Dispose();
                throw;
            }
        }

        /// <summary>
        /// The server's ETag unquoted, which is the contents' SHA-256, as it came: a value that is not one is
        /// left for the caller to refuse, or for <see cref="ResponseStream"/> to fail to match. Null when there is none.
        /// </summary>
        /// <summary>An enum in a query as its JSON is written (<see cref="CamelCaseEnumConverter{TEnum}"/>): <c>page</c>, not <c>Page</c>.</summary>
        private static string QueryValue<TEnum>(TEnum value)
            where TEnum : struct, Enum
        {
            return JsonNamingPolicy.CamelCase.ConvertName(value.ToString());
        }

        private static string? ETagOf(HttpResponseMessage response)
        {
            return response.Headers.ETag?.Tag.Trim('"');
        }

        public Task<PathEncryption> GetEncryptionAsync(string path, CancellationToken cancellationToken = default)
        {
            return _connection.SendAsync(
                HttpMethod.Get,
                $"{_base}/directories/encryption?{EntryReference.ForPath(ShelfPath.Normalize(path)).ToQuery()}",
                ByteShelfJsonContext.Default.PathEncryption,
                cancellationToken);
        }

        public Task<ShelfDirectory> EncryptDirectoryAsync(EntryReference directory, string check, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(directory);
            return _connection.SendAsync(
                HttpMethod.Put,
                $"{_base}/directories/encryption?{directory.ToQuery()}",
                new SetFolderEncryptionRequest { Check = check },
                ByteShelfJsonContext.Default.SetFolderEncryptionRequest,
                ByteShelfJsonContext.Default.ShelfDirectory,
                cancellationToken);
        }

        public Task<ShelfDirectory> RemoveDirectoryEncryptionAsync(EntryReference directory, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(directory);
            return _connection.SendAsync(
                HttpMethod.Delete,
                $"{_base}/directories/encryption?{directory.ToQuery()}",
                ByteShelfJsonContext.Default.ShelfDirectory,
                cancellationToken);
        }

        public Task<ShelfDirectory> CreateDirectoryAsync(string path, CancellationToken cancellationToken = default)
        {
            return _connection.SendAsync(
                HttpMethod.Post,
                $"{_base}/directories",
                new CreateDirectoryRequest { Path = ShelfPath.Normalize(path) },
                ByteShelfJsonContext.Default.CreateDirectoryRequest,
                ByteShelfJsonContext.Default.ShelfDirectory,
                cancellationToken);
        }

        public Task<ShelfFile> MoveFileAsync(EntryReference file, string toPath, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(file);
            return _connection.SendAsync(
                HttpMethod.Post,
                $"{_base}/files/move?{file.ToQuery()}",
                new MoveRequest { ToPath = ShelfPath.Normalize(toPath) },
                ByteShelfJsonContext.Default.MoveRequest,
                ByteShelfJsonContext.Default.ShelfFile,
                cancellationToken);
        }

        public Task<ShelfDirectory> MoveDirectoryAsync(EntryReference directory, string toPath, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(directory);
            return _connection.SendAsync(
                HttpMethod.Post,
                $"{_base}/directories/move?{directory.ToQuery()}",
                new MoveRequest { ToPath = ShelfPath.Normalize(toPath) },
                ByteShelfJsonContext.Default.MoveRequest,
                ByteShelfJsonContext.Default.ShelfDirectory,
                cancellationToken);
        }

        public Task<TrashEntry> DeleteFileAsync(EntryReference file, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(file);
            return _connection.SendAsync(HttpMethod.Delete, $"{_base}/files?{file.ToQuery()}", ByteShelfJsonContext.Default.TrashEntry, cancellationToken);
        }

        public Task<TrashEntry> DeleteDirectoryAsync(EntryReference directory, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(directory);
            return _connection.SendAsync(HttpMethod.Delete, $"{_base}/directories?{directory.ToQuery()}", ByteShelfJsonContext.Default.TrashEntry, cancellationToken);
        }

        public Task<IReadOnlyList<TrashEntry>> GetTrashAsync(CancellationToken cancellationToken = default)
        {
            return _connection.SendAsync(HttpMethod.Get, $"{_base}/trash", ByteShelfJsonContext.Default.IReadOnlyListTrashEntry, cancellationToken);
        }

        public Task<DeletionTree> ListDeletionAsync(Guid deletionId, string? under = null, string? after = null, int? limit = null, CancellationToken cancellationToken = default)
        {
            TreeQuery page = new TreeQuery { Under = under, Limit = limit, After = after }.Normalize();
            return _connection.SendAsync(HttpMethod.Get, $"{_base}/trash/{deletionId:D}/tree?{page.ToQuery()}", ByteShelfJsonContext.Default.DeletionTree, cancellationToken);
        }

        public Task RestoreAsync(Guid deletionId, CancellationToken cancellationToken = default)
        {
            return _connection.SendAsync(HttpMethod.Post, $"{_base}/trash/{deletionId:D}/restore", cancellationToken);
        }

        public Task EmptyTrashAsync(CancellationToken cancellationToken = default)
        {
            return _connection.SendAsync(HttpMethod.Delete, $"{_base}/trash", cancellationToken);
        }

        public Task<IReadOnlyList<ShelfAccessGrant>> GetGrantsAsync(CancellationToken cancellationToken = default)
        {
            return _connection.SendAsync(HttpMethod.Get, $"{_base}/access", ByteShelfJsonContext.Default.IReadOnlyListShelfAccessGrant, cancellationToken);
        }

        public Task<ShelfAccessGrant> SetGrantAsync(Guid userId, ShelfAccessPermission permission, CancellationToken cancellationToken = default)
        {
            ShelfGrants.ValidatePermission(permission);
            return _connection.SendAsync(
                HttpMethod.Put,
                $"{_base}/access/{userId:D}",
                new SetShelfAccessRequest { Permission = permission },
                ByteShelfJsonContext.Default.SetShelfAccessRequest,
                ByteShelfJsonContext.Default.ShelfAccessGrant,
                cancellationToken);
        }

        public Task RemoveGrantAsync(Guid userId, CancellationToken cancellationToken = default)
        {
            return _connection.SendAsync(HttpMethod.Delete, $"{_base}/access/{userId:D}", cancellationToken);
        }

        public Task<IReadOnlyList<ShelfKeyInfo>> GetKeysAsync(CancellationToken cancellationToken = default)
        {
            return _connection.SendAsync(HttpMethod.Get, $"{_base}/keys", ByteShelfJsonContext.Default.IReadOnlyListShelfKeyInfo, cancellationToken);
        }

        public Task<CreatedShelfKey> CreateKeyAsync(string name, ShelfPermission permission, CancellationToken cancellationToken = default)
        {
            ShelfKeys.ValidatePermission(permission);
            return _connection.SendAsync(
                HttpMethod.Post,
                $"{_base}/keys",
                new CreateShelfKeyRequest { Name = name, Permission = permission },
                ByteShelfJsonContext.Default.CreateShelfKeyRequest,
                ByteShelfJsonContext.Default.CreatedShelfKey,
                cancellationToken);
        }

        public Task<ShelfKeyGrantInfo> SetKeyGrantAsync(Guid keyId, ShelfPermission permission, CancellationToken cancellationToken = default)
        {
            ShelfKeys.ValidatePermission(permission);
            return _connection.SendAsync(
                HttpMethod.Put,
                KeyGrantUri(keyId),
                new SetShelfKeyGrantRequest { Permission = permission },
                ByteShelfJsonContext.Default.SetShelfKeyGrantRequest,
                ByteShelfJsonContext.Default.ShelfKeyGrantInfo,
                cancellationToken);
        }

        public Task RemoveKeyGrantAsync(Guid keyId, CancellationToken cancellationToken = default)
        {
            return _connection.SendAsync(HttpMethod.Delete, KeyGrantUri(keyId), cancellationToken);
        }

        /// <summary>The key's grant on this shelf, which the key routes name the key first.</summary>
        private string KeyGrantUri(Guid keyId)
        {
            return $"api/keys/{keyId:D}/grants/{Uri.EscapeDataString(Name)}";
        }

        /// <summary>Sends the whole file in one streamed request, which cannot be repeated after a refused token.</summary>
        private Task<ShelfFile> PutAsync(NormalizedUpload upload, UploadSource source, CancellationToken cancellationToken)
        {
            string uri = $"{_base}/content?{EntryReference.ForPath(upload.Path).ToQuery()}&overwrite={QueryFlag(upload.Overwrite)}&encrypted={QueryFlag(upload.Encrypted)}";
            return PutBodyAsync(uri, source, upload.ContentType, cancellationToken);
        }

        /// <summary>Swaps a file's contents in one streamed request, as <see cref="PutAsync"/> stores one.</summary>
        private Task<ShelfFile> PutSwapAsync(ShelfFile file, UploadSource source, bool encrypted, CancellationToken cancellationToken)
        {
            string uri = $"{_base}/content/swap?{EntryReference.ForId(file.Id).ToQuery()}&sha256={Uri.EscapeDataString(file.Sha256)}&encrypted={QueryFlag(encrypted)}";
            return PutBodyAsync(uri, source, contentType: null, cancellationToken);
        }

        private static string QueryFlag(bool value)
        {
            return value ? "true" : "false";
        }

        /// <summary>
        /// Sends <paramref name="source"/> as the body of one streamed PUT to <paramref name="uri"/>, typed
        /// <paramref name="contentType"/> when given, which cannot be repeated after a refused token.
        /// </summary>
        private async Task<ShelfFile> PutBodyAsync(string uri, UploadSource source, string? contentType, CancellationToken cancellationToken)
        {
            using HttpResponseMessage response = await _connection.SendRawAsync(
                () =>
                {
                    StreamContent body = new StreamContent(source.Stream);
                    body.Headers.ContentLength = source.SizeBytes;
                    if (contentType != null)
                    {
                        body.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
                    }

                    return new HttpRequestMessage(HttpMethod.Put, uri) { Content = body };
                },
                cancellationToken,
                canRetry: false).ConfigureAwait(false);

            return await ApiConnection.ReadAsync(response, ByteShelfJsonContext.Default.ShelfFile, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Stores a file as a resumable upload (<see cref="UploadInChunksAsync(UploadSource, Func{CancellationToken, Task{UploadSession}}, CancellationToken)"/>).</summary>
        private Task<ShelfFile> UploadInChunksAsync(NormalizedUpload upload, UploadSource source, CancellationToken cancellationToken)
        {
            return UploadInChunksAsync(
                source,
                token => _connection.SendAsync(
                    HttpMethod.Post,
                    $"{_base}/uploads",
                    new StartUploadRequest
                    {
                        Path = upload.Path,
                        SizeBytes = source.SizeBytes,
                        ContentType = upload.ContentType,
                        Overwrite = upload.Overwrite,
                        Description = upload.Description,
                        Encrypted = upload.Encrypted,
                    },
                    ByteShelfJsonContext.Default.StartUploadRequest,
                    ByteShelfJsonContext.Default.UploadSession,
                    token),
                cancellationToken);
        }

        /// <summary>Swaps a file's contents as a resumable upload, as <see cref="UploadInChunksAsync(NormalizedUpload, UploadSource, CancellationToken)"/> stores one.</summary>
        private Task<ShelfFile> SwapInChunksAsync(ShelfFile file, UploadSource source, bool encrypted, CancellationToken cancellationToken)
        {
            return UploadInChunksAsync(
                source,
                token => _connection.SendAsync(
                    HttpMethod.Post,
                    $"{_base}/uploads/swap",
                    new StartContentSwapRequest { FileId = file.Id, Sha256 = file.Sha256, SizeBytes = source.SizeBytes, Encrypted = encrypted },
                    ByteShelfJsonContext.Default.StartContentSwapRequest,
                    ByteShelfJsonContext.Default.UploadSession,
                    token),
                cancellationToken);
        }

        /// <summary>
        /// Starts a resumable upload with <paramref name="start"/>, sends the content a chunk at a time,
        /// and completes it. A chunk that is interrupted (<see cref="IsInterruption"/>) is resumed from
        /// where the server says the upload stands, up to <see cref="MaxResumes"/> times in a row. Any
        /// other failure aborts the upload, so its reservation against the quota does not linger until
        /// it expires.
        /// </summary>
        private async Task<ShelfFile> UploadInChunksAsync(UploadSource source, Func<CancellationToken, Task<UploadSession>> start, CancellationToken cancellationToken)
        {
            UploadSession session = await start(cancellationToken).ConfigureAwait(false);

            string uploadUri = $"{_base}/uploads/{session.Id:D}";
            try
            {
                byte[] chunk = new byte[(int)Math.Min(_options.ChunkBytes, Math.Max(source.SizeBytes, 1))];
                long offset = 0;
                int resumes = 0;
                while (offset < source.SizeBytes)
                {
                    int length = (int)Math.Min(chunk.Length, source.SizeBytes - offset);
                    await source.Stream.ReadExactlyAsync(chunk.AsMemory(0, length), cancellationToken).ConfigureAwait(false);

                    string chunkUri = $"{uploadUri}?offset={offset.ToString(CultureInfo.InvariantCulture)}";
                    try
                    {
                        using HttpResponseMessage sent = await _connection.SendRawAsync(
                            () => new HttpRequestMessage(HttpMethod.Put, chunkUri) { Content = new ByteArrayContent(chunk, 0, length) },
                            cancellationToken).ConfigureAwait(false);

                        offset += length;
                        resumes = 0;
                    }
                    catch (Exception exception) when (resumes < MaxResumes && IsInterruption(exception, cancellationToken))
                    {
                        // The chunk may have arrived though its answer did not, so the server says where to go on.
                        resumes++;
                        offset = await ResumeOffsetAsync(uploadUri, source.SizeBytes, cancellationToken).ConfigureAwait(false);
                        source.Stream.Position = offset;
                    }
                }

                return await _connection.SendAsync(HttpMethod.Post, $"{uploadUri}/complete", ByteShelfJsonContext.Default.ShelfFile, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                await AbortAsync(uploadUri).ConfigureAwait(false);
                throw;
            }
        }

        /// <summary>
        /// Whether a chunk failed on the way rather than being refused, so sending on from the server's
        /// count can work: the connection broke, the client's own timeout ran out, the server failed
        /// (5xx, except 507 for the quota), or it holds a different count than the chunk assumed (409).
        /// </summary>
        private static bool IsInterruption(Exception exception, CancellationToken cancellationToken)
        {
            return exception switch
            {
                HttpRequestException => true,
                OperationCanceledException => !cancellationToken.IsCancellationRequested,
                ByteShelfException refused => refused.Code == ErrorCodes.Conflict
                    || (refused.StatusCode is HttpStatusCode status && (int)status >= 500 && status != HttpStatusCode.InsufficientStorage),
                _ => false,
            };
        }

        /// <summary>The offset the next chunk starts at, by the server's count of what the upload holds.</summary>
        /// <exception cref="ByteShelfException">The server answered a count outside the upload.</exception>
        private async Task<long> ResumeOffsetAsync(string uploadUri, long sizeBytes, CancellationToken cancellationToken)
        {
            UploadSession progress = await _connection.SendAsync(HttpMethod.Get, uploadUri, ByteShelfJsonContext.Default.UploadSession, cancellationToken).ConfigureAwait(false);
            return progress.ReceivedBytes >= 0 && progress.ReceivedBytes <= sizeBytes
                ? progress.ReceivedBytes
                : throw new ByteShelfException($"The server holds {progress.ReceivedBytes} bytes of an upload of {sizeBytes}.", code: null);
        }

        /// <summary>
        /// Aborts an upload after a failure, as far as it can within <see cref="AbortTimeout"/> and even
        /// when the caller cancelled. The upload expires on its own anyway, and the failure that led here
        /// is the one to report, so nothing this throws escapes.
        /// </summary>
        private async Task AbortAsync(string uploadUri)
        {
            using CancellationTokenSource timeout = new CancellationTokenSource(AbortTimeout);
            try
            {
                await _connection.SendAsync(HttpMethod.Delete, uploadUri, timeout.Token).ConfigureAwait(false);
            }
            catch (ByteShelfException)
            {
            }
            catch (HttpRequestException)
            {
            }
            catch (OperationCanceledException)
            {
                // The timeout above, or HttpClient.Timeout.
            }
        }
    }
}
