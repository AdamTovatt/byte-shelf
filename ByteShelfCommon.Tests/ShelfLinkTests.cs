using System.Text.Json;
using ByteShelfCommon.Serialization;

namespace ByteShelfCommon.Tests
{
    public class ShelfLinkTests
    {
        private static readonly LinkMaker Maker = new LinkMaker { Kind = LinkMakerKind.Key, Id = Guid.Parse("6f1c1e4e-3c55-4c3b-9f1e-4f7a0e8b2d11"), Name = "job", IsCaller = true };
        private static readonly DateTimeOffset At = new DateTimeOffset(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

        [Fact]
        public void Listing_EachKind_IsWrittenWithItsKindFirstAndReadBackAsThatKind()
        {
            ShelfLink[] links =
            [
                new ShareLinkListing { Id = Guid.NewGuid(), Entry = SharedEntryKind.Folder, EntryId = Guid.NewGuid(), Opens = ShareOpens.Page, Path = null, CreatedBy = Maker, CreatedAt = At, ExpiresAt = At },
                new UploadLinkListing { Id = Guid.NewGuid(), Path = "/in/a.txt", Overwrite = true, Description = "the report", CreatedBy = Maker, CreatedAt = At, ExpiresAt = At },
            ];

            string json = JsonSerializer.Serialize<IReadOnlyList<ShelfLink>>(links, ByteShelfJsonContext.Default.IReadOnlyListShelfLink);
            IReadOnlyList<ShelfLink> read = JsonSerializer.Deserialize(json, ByteShelfJsonContext.Default.IReadOnlyListShelfLink)!;

            Assert.StartsWith("[{\"kind\":\"share\",", json, StringComparison.Ordinal);
            Assert.Contains("},{\"kind\":\"upload\",", json, StringComparison.Ordinal);
            ShareLinkListing share = Assert.IsType<ShareLinkListing>(read[0]);
            UploadLinkListing upload = Assert.IsType<UploadLinkListing>(read[1]);
            Assert.Equal((SharedEntryKind.Folder, ((ShareLinkListing)links[0]).EntryId, ShareOpens.Page, (string?)null), (share.Entry, share.EntryId, share.Opens, share.Path));
            Assert.Equal(("/in/a.txt", true, "the report"), (upload.Path, upload.Overwrite, upload.Description));
        }
    }
}
