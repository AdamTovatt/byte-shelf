using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Shared.Errors;
using ByteShelf.Server.Storage.Models;
using ByteShelf.Server.Tests.TestUtilities;
using ByteShelfCommon;

namespace ByteShelf.Server.Tests.Access
{
    /// <summary>
    /// Who may go on with an upload: its starter while it may still store what the upload stores (a grant
    /// can change meanwhile), anyone else only with write access.
    /// </summary>
    public class ShelfAccessTests
    {
        private static readonly Shelf Shelf = new Shelf { Id = Guid.NewGuid(), Name = "docs", CreatedAt = TestInstants.Now, UpdatedAt = TestInstants.Now };
        private static readonly KeyCaller Starter = ShelfCaller.ForKey(new ShelfKey { Id = Guid.NewGuid(), Name = "job", SecretSha256 = new string('0', 64), CreatedAt = TestInstants.Now });

        private static readonly StoreAtPath NewFile = new StoreAtPath("/a.txt", Overwrite: false, Description: null);
        private static readonly StoreAtPath Overwrite = new StoreAtPath("/a.txt", Overwrite: true, Description: null);
        private static readonly ContentSwap Swap = new ContentSwap(Guid.NewGuid(), new string('a', 64));

        public static TheoryData<UploadTarget, ShelfPermission> StartersUploadsItMayStillStore => new TheoryData<UploadTarget, ShelfPermission>
        {
            { NewFile, ShelfPermission.AddOnly },
            { Overwrite, ShelfPermission.ReadWrite },
            { Swap, ShelfPermission.ReadWrite },
        };

        public static TheoryData<UploadTarget, ShelfPermission> StartersUploadsItMayNoLongerStore => new TheoryData<UploadTarget, ShelfPermission>
        {
            { NewFile, ShelfPermission.Read },
            { Overwrite, ShelfPermission.AddOnly },
            { Swap, ShelfPermission.AddOnly },
        };

        [Theory]
        [MemberData(nameof(StartersUploadsItMayStillStore))]
        public void RequireUpload_ItsStarterThatMayStillStoreIt_Passes(UploadTarget target, ShelfPermission permission)
        {
            ShelfAccess access = ShelfAccess.ForKey(Shelf, Starter, permission);

            access.RequireUpload(Upload(Starter.Reference, target));
        }

        [Theory]
        [MemberData(nameof(StartersUploadsItMayNoLongerStore))]
        public void RequireUpload_ItsStarterThatMayNoLongerStoreIt_IsRefused(UploadTarget target, ShelfPermission permission)
        {
            ShelfAccess access = ShelfAccess.ForKey(Shelf, Starter, permission);

            Assert.Throws<PermissionDeniedException>(() => access.RequireUpload(Upload(Starter.Reference, target)));
        }

        [Fact]
        public void RequireUpload_SomeoneElsesWithoutWrite_IsRefused()
        {
            ShelfAccess access = ShelfAccess.ForKey(Shelf, Starter, ShelfPermission.AddOnly);

            Assert.Throws<PermissionDeniedException>(() => access.RequireUpload(Upload(new ShelfCallerReference(ShelfCallerKind.User, Guid.NewGuid()), NewFile)));
        }

        private static UploadRecord Upload(ShelfCallerReference startedBy, UploadTarget target)
        {
            return new UploadRecord
            {
                Id = Guid.NewGuid(),
                ShelfId = Shelf.Id,
                StartedBy = startedBy,
                Target = target,
                ContentType = "text/plain",
                SizeBytes = 1,
                ReceivedBytes = 0,
                Encrypted = false,
                IsResumable = true,
                CreatedAt = TestInstants.Now,
                LastActivityAt = TestInstants.Now,
            };
        }
    }
}
