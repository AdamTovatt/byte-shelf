using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using ByteShelf.Server.Metadata.Services;
using ByteShelf.Server.Storage.Models;
using ByteShelf.Server.Storage.Repositories;
using ByteShelf.Server.Tests.TestUtilities;
using ByteShelfCommon;
using Microsoft.Extensions.DependencyInjection;

namespace ByteShelf.Server.Tests.Shares
{
    /// <summary>
    /// What a share link's page reads of what plugins found in a file's contents, through
    /// <c>/api/shares/{code}/documents</c>: their documents about the contents alone, of a file the link reaches,
    /// and nothing the server read of the contents, such as where a photo was taken.
    /// </summary>
    public sealed class SharedDocumentsTests : IAsyncLifetime
    {
        // What the photo's EXIF says, which the server reads into its own metadata and must not tell a link's holder.
        private const double Latitude = 59.3293;
        private const double Longitude = 18.0686;
        private const string TakenAt = "2024:06:01 14:30:00";
        private const string Make = "Apple";
        private const string Model = "iPhone 15";

        private ServerTestHost _host = null!;
        private ShelfFile _photo = null!;
        private ShelfFile _outside = null!;
        private ShelfFile _bare = null!;

        public async Task InitializeAsync()
        {
            _host = await ServerTestHost.StartAsync(services => new TestMetadataPlugins(TestMetadataPlugins.Declaration).AddTo(services));
            await _host.CreateShelfAsync("docs");
            _photo = await _host.PutAsAdminAsync("docs", "/holiday/photo.jpg", TestMedia.Photo(TakenAt, "+02:00", (Latitude, Longitude), Make, Model), "image/jpeg");
            _outside = await _host.PutAsAdminAsync("docs", "/outside.jpg", TestMedia.Photo(), "image/jpeg");
            _bare = await _host.PutAsAdminAsync("docs", "/holiday/bare.txt", "nothing found in it"u8.ToArray(), "text/plain");
            await _host.Services.ReadMetadataAsync();
            Assert.True(await _host.Services.RecordContentDocumentAsync(_photo.Sha256, "{\"width\":10}"));
            Assert.True(await _host.Services.RecordContentDocumentAsync(_outside.Sha256, "{\"width\":20}"));
            await _host.Services.SetFileDocumentAsync(_photo.Id, "{\"rating\":4}");
        }

        public async Task DisposeAsync()
        {
            await _host.DisposeAsync();
        }

        [Fact]
        public async Task Documents_OfAFileItReaches_AreThePluginsDocumentsAboutTheContentsAlone()
        {
            string code = await PageCodeAsync("/holiday");

            string byPath = await _host.AnonymousClient.GetStringAsync($"/api/shares/{code}/documents?path=/photo.jpg");
            string byId = await _host.AnonymousClient.GetStringAsync($"/api/shares/{code}/documents?id={_photo.Id}");

            Assert.Equal($"{{\"contents\":{{\"{TestPluginMetadata.Plugin}\":{{\"width\":10}}}}}}", byPath);
            Assert.Equal(byPath, byId);
        }

        [Fact]
        public async Task Documents_OfAPhotoWithAPosition_SayNothingTheServerReadOfIt()
        {
            FileMetadata read = (await _host.AdminClient.GetFromJsonAsync<FileMetadata>("/api/shelves/docs/files/metadata?path=/holiday/photo.jpg"))!;
            Assert.Equal((Latitude, Longitude, $"{Make} {Model}"), (Math.Round(read.Latitude!.Value, 4), Math.Round(read.Longitude!.Value, 4), read.Camera));
            string code = await PageCodeAsync("/holiday");

            string json = await _host.AnonymousClient.GetStringAsync($"/api/shares/{code}/documents?path=/photo.jpg");

            // The EXIF values above as any of them would be written, and the names of what the server and the
            // plugins keep beside the contents documents.
            string[] values = [FirstDecimal(Latitude), FirstDecimal(Longitude), Make, Model, TakenAt[..4]];
            foreach (string told in values.Concat(["latitude", "camera", "takenAt", "rating", "fileDocument", "fileVersion"]))
            {
                Assert.DoesNotContain(told, json, StringComparison.OrdinalIgnoreCase);
            }
        }

        [Fact]
        public async Task Documents_OfAFileNoPluginFoundAnythingIn_AreNone()
        {
            string code = await PageCodeAsync("/holiday");

            string json = await _host.AnonymousClient.GetStringAsync($"/api/shares/{code}/documents?path=/bare.txt");

            Assert.Equal("{\"contents\":{}}", json);
        }

        [Fact]
        public async Task Documents_OfAFileOutsideTheFolder_AreNotFound()
        {
            string code = await PageCodeAsync("/holiday");

            HttpResponseMessage response = await _host.AnonymousClient.GetAsync($"/api/shares/{code}/documents?id={_outside.Id}");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        [Fact]
        public async Task Documents_ByAPathThatClimbsOutOfTheFolder_AreRefused()
        {
            string code = await PageCodeAsync("/holiday");

            HttpResponseMessage response = await _host.AnonymousClient.GetAsync($"/api/shares/{code}/documents?path=/../outside.jpg");

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [Fact]
        public async Task Documents_ThroughAFileLinkThatOpensAsAPage_AreItsFilesAlone()
        {
            string code = await PageCodeAsync("/holiday/photo.jpg");

            string byNeither = await _host.AnonymousClient.GetStringAsync($"/api/shares/{code}/documents");
            string byItsId = await _host.AnonymousClient.GetStringAsync($"/api/shares/{code}/documents?id={_photo.Id}");
            HttpResponseMessage byAnotherId = await _host.AnonymousClient.GetAsync($"/api/shares/{code}/documents?id={_outside.Id}");

            Assert.Equal($"{{\"contents\":{{\"{TestPluginMetadata.Plugin}\":{{\"width\":10}}}}}}", byNeither);
            Assert.Equal(byNeither, byItsId);
            Assert.Equal(HttpStatusCode.NotFound, byAnotherId.StatusCode);
        }

        [Fact]
        public async Task ContentsDocuments_OfAnEncryptedFile_AreNone()
        {
            // The photo's own contents, whose documents are kept, as an encrypted file would name them: a link
            // never reaches one, so only the service shows it holds them back.
            using IServiceScope scope = _host.Services.CreateScope();
            FileRecord photo = (await scope.ServiceProvider.GetRequiredService<IFileRepository>().GetByIdAsync(_photo.Id))!;
            FileRecord encrypted = new FileRecord
            {
                Id = photo.Id,
                ShelfId = photo.ShelfId,
                DirectoryId = photo.DirectoryId,
                Name = photo.Name,
                ContentType = photo.ContentType,
                SizeBytes = photo.SizeBytes,
                Sha256 = photo.Sha256,
                CreatedAt = photo.CreatedAt,
                UpdatedAt = photo.UpdatedAt,
                Encrypted = true,
            };
            FileMetadataService metadata = scope.ServiceProvider.GetRequiredService<FileMetadataService>();

            Assert.NotEmpty(await metadata.GetContentsDocumentsAsync(photo));
            Assert.Empty(await metadata.GetContentsDocumentsAsync(encrypted));
        }

        [Fact]
        public async Task Documents_OfALinkThatOpensAsTheFile_AreNotFound()
        {
            string code = ServerTestHost.SecretOf((await _host.ShareAsAdminAsync("docs", "/holiday/photo.jpg", "file")).Url);

            HttpResponseMessage response = await _host.AnonymousClient.GetAsync($"/api/shares/{code}/documents");

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        /// <summary>A degree to its first decimal, cut rather than rounded, as any longer writing of it starts.</summary>
        private static string FirstDecimal(double degrees)
        {
            return (Math.Truncate(degrees * 10) / 10).ToString("0.0", CultureInfo.InvariantCulture);
        }

        private async Task<string> PageCodeAsync(string path)
        {
            return ServerTestHost.SecretOf((await _host.ShareAsAdminAsync("docs", path, opens: "page")).Url);
        }
    }
}
