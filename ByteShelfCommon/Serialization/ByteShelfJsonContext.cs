using System.Text.Json.Serialization;

namespace ByteShelfCommon.Serialization
{
    /// <summary>
    /// Source-generated JSON for every contract type, camelCase like the server, so clients serialize
    /// without reflection and stay AOT-compatible. A file's reactions, in a record and in the list of who gave them, are
    /// read through <see cref="KnownReactionsConverter{TItem}"/>, wherever they are.
    /// </summary>
    [JsonSourceGenerationOptions(
        PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Converters = [typeof(KnownReactionsConverter<ReactionCount>), typeof(KnownReactionsConverter<GivenReaction>)])]
    [JsonSerializable(typeof(ErrorResponse))]
    [JsonSerializable(typeof(ShelfFile))]
    [JsonSerializable(typeof(FileMetadata))]
    [JsonSerializable(typeof(PluginFileDetails))]
    [JsonSerializable(typeof(PluginFieldValue))]
    [JsonSerializable(typeof(SetPluginMetadataRequest))]
    [JsonSerializable(typeof(ShareLink))]
    [JsonSerializable(typeof(PathEncryption))]
    [JsonSerializable(typeof(SetFolderEncryptionRequest))]
    [JsonSerializable(typeof(UploadLink))]
    [JsonSerializable(typeof(CreateUploadLinkRequest))]
    [JsonSerializable(typeof(ShelfLink))]
    [JsonSerializable(typeof(IReadOnlyList<ShelfLink>))]
    [JsonSerializable(typeof(ShelfDirectory))]
    [JsonSerializable(typeof(DirectoryListing))]
    [JsonSerializable(typeof(DirectoryTree))]
    [JsonSerializable(typeof(ShelfInfo))]
    [JsonSerializable(typeof(IReadOnlyList<ShelfInfo>))]
    [JsonSerializable(typeof(CreateShelfRequest))]
    [JsonSerializable(typeof(UpdateShelfRequest))]
    [JsonSerializable(typeof(CreateDirectoryRequest))]
    [JsonSerializable(typeof(MoveRequest))]
    [JsonSerializable(typeof(SetDescriptionRequest))]
    [JsonSerializable(typeof(MoveEntriesRequest))]
    [JsonSerializable(typeof(IReadOnlyList<EntryMoveResult>))]
    [JsonSerializable(typeof(SetDescriptionsRequest))]
    [JsonSerializable(typeof(IReadOnlyList<DescriptionResult>))]
    [JsonSerializable(typeof(SetReactionsRequest))]
    [JsonSerializable(typeof(IReadOnlyList<ReactionResult>))]
    [JsonSerializable(typeof(GivenReaction))]
    [JsonSerializable(typeof(IReadOnlyList<GivenReaction>))]
    [JsonSerializable(typeof(ReactionCount))]
    [JsonSerializable(typeof(FileSearchResults))]
    [JsonSerializable(typeof(DuplicateSearchResults))]
    [JsonSerializable(typeof(StartUploadRequest))]
    [JsonSerializable(typeof(StartContentSwapRequest))]
    [JsonSerializable(typeof(UploadSession))]
    [JsonSerializable(typeof(TrashEntry))]
    [JsonSerializable(typeof(IReadOnlyList<TrashEntry>))]
    [JsonSerializable(typeof(DeletionTree))]
    [JsonSerializable(typeof(ShelfAccessGrant))]
    [JsonSerializable(typeof(IReadOnlyList<ShelfAccessGrant>))]
    [JsonSerializable(typeof(SetShelfAccessRequest))]
    [JsonSerializable(typeof(ShelfKeyInfo))]
    [JsonSerializable(typeof(IReadOnlyList<ShelfKeyInfo>))]
    [JsonSerializable(typeof(CreateShelfKeyRequest))]
    [JsonSerializable(typeof(CreatedShelfKey))]
    [JsonSerializable(typeof(ShelfKeyGrantInfo))]
    [JsonSerializable(typeof(IReadOnlyList<ShelfKeyGrantInfo>))]
    [JsonSerializable(typeof(SetShelfKeyGrantRequest))]
    [JsonSerializable(typeof(UserInfo))]
    [JsonSerializable(typeof(IReadOnlyList<UserInfo>))]
    [JsonSerializable(typeof(CreateUserRequest))]
    [JsonSerializable(typeof(UpdateRolesRequest))]
    [JsonSerializable(typeof(UpdatePasswordRequest))]
    [JsonSerializable(typeof(RequestPasswordResetRequest))]
    [JsonSerializable(typeof(CompletePasswordResetRequest))]
    [JsonSerializable(typeof(SignInRequest))]
    [JsonSerializable(typeof(SessionTokens))]
    [JsonSerializable(typeof(RefreshTokenRequest))]
    [JsonSerializable(typeof(ReplicationStatus))]
    [JsonSerializable(typeof(ServerVersion))]
    [JsonSerializable(typeof(PairWithPrimaryRequest))]
    [JsonSerializable(typeof(PairingCodeResponse))]
    [JsonSerializable(typeof(PromoteResponse))]
    public sealed partial class ByteShelfJsonContext : JsonSerializerContext
    {
    }
}
