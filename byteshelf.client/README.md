# byteshelf.client

The ByteShelf web UI: React, TypeScript, Vite, Tailwind and TanStack Query, built on the house
template. Everyone browses the shelves they reach, searches a folder and everything below it by
name, description, the title or camera read from its contents, or what plugins keep in fields they
have searched (the options at the search field's end narrow it: "Duplicates only" to the files with the
same contents, "No description" to the files still to describe, a reaction to the files given it, by anyone or
only by the reader), uploads (dropping files on a directory works too), opens and
downloads files, previews them over the page (images, video, audio, PDFs and text), shows a file's
details with what the server read from its contents (`FileDetailsDialog`: when and where a photo was
taken, the camera, a video's length, a PDF's title and pages), who reacted to it how, and the fields plugins
declare, reacts to files (`ReactionChips`: a row's chips give or take back the reader's own of a kind, and its
menu and the details pick any kind), describes,
shares by a link, moves, renames and deletes them, encrypts files and folders with a password, and restores them from the
trash or previews or downloads a deleted file from it without restoring it (a replica's trash too).
Everyone also approves apps (MCP clients) that ask to reach their shelves, and sees and disconnects them in
Settings.
Admins also create shelves and users, set quotas, give access from a shelf or from a user, make keys
and give a key other shelves (a key row's Shelves control in shelf settings), and on the Replication
page pair replicas, see how far behind each is, remove one, and promote a replica; their Settings list
the server's plugins, and why one was skipped or its part in the web UI failed.

`src/ui` is the UI library: buttons, fields, cards, dialogs, menus, page layout and the sidebar, with
the colour, type and icon systems and the Tailwind preset they need. A dialog takes the focus, keeps Tab
in it and gives the focus back; of several, the last to open is on top and has the keys, and the lowest
dims the page (`ui/hooks/useOverlay.ts`). It was copied from the house component library, trimmed to
what ByteShelf uses; pages import from `src/ui`, and what plugins are not to have of it, as they have
all that exports, from its own file. `src/components` holds what the library lacks:
app-specific pieces (the form dialog, the password dialog, the quota field) and a few generic ones
written for this app (`CardList`, `MiddleTruncatedName`). The file picker is a hook,
`hooks/useFilePicker.tsx`. A dialog that code shows, rather than a page's own state, such as a password
prompt or a file action's, is held by `contexts/DialogHost.tsx`, apart from the pages, so one stays as
it is while the preview under it opens or closes, but for a prompt of what is then gone: the preview's, a
folder's as it opens, or a viewer's. All close as the shelf or page they were shown on is left.

## Working on it

```bash
npm ci
npm run dev        # Vite on port 44903, forwarding /api, /plugins, /mcp, /oauth, /.well-known/oauth-*, /llms.txt and /swagger to the server (ASPNETCORE_URLS, else :5190)
npm run lint
npm test           # Vitest
npm run test:e2e   # Playwright: builds the UI and the plugins its config names, adds e2e/albumPlugin, starts the server on a root of its own, runs e2e/
npm run build      # into dist/, which a published server serves
```

Before the first `npm run test:e2e`, install its browser with `npx playwright install chromium`. The plugins'
server parts, which it builds, need the .NET SDK, and the video plugin's first build downloads its ffmpeg, so it
needs the network. The video plugin's test makes its video with that ffmpeg, which is for Linux on x64 or arm64
alone, so the e2e tests run there.

`src/lib/encryption/interop.test.ts` checks typage (`age-encryption`) decrypts `dotnet.age`, an age
file ByteShelfClient wrote, and matches `dotnet-check.txt`, a folder check it made; ByteShelfClient's
tests check the other way round.

`src/types/api.ts` is generated from the server's OpenAPI document, never edited by hand. After an API
change, start the server in schema-only mode (it needs no root or database) where codegen reads it,
then generate:

```bash
ASPNETCORE_URLS=http://localhost:5190 dotnet run --project ../ByteShelf.Server --no-launch-profile -- --schema-only
npm run codegen    # in a second terminal
```

## How it fits together

- **Calls:** `services/apiClient.ts` wraps `openapi-fetch` over the generated types. It sends the
  session's access token, renews it when it is about to run out, and renews and resends once on a 401
  that challenges the token; a 401 without a challenge (a wrong current password) is an answer.
- **The session** is kept in `localStorage`, shared by every tab. A refresh token works once, so
  renewals run one at a time across tabs (the Web Locks API), and each first takes up a token another
  tab renewed to. Signing out ends the session on the server too. The access token also rides in an
  `HttpOnly` cookie on `/api/open` only, which the server sets and clears; the app never reads it. A page
  whose session ends, by signing out here or in another tab or as a request finds that the server ended
  it, or is another user's once it looks, starts anew (`contexts/AuthContext.tsx`), holding nothing it
  decrypted, or a plugin kept in memory, for whoever signs in next. `lib/startupToast.ts` leaves a toast
  for the page it starts.
- **Passkeys:** the sign-in page has a passkey button and, where the browser offers it, the saved
  passkeys as suggestions in the email field (`hooks/usePasskeySignIn.ts`), asking the server for a
  new ceremony before the one offered runs out. Settings adds, renames and removes them
  (`components/PasskeysSection.tsx`); a new one is named after the browser and device
  (`lib/deviceName.ts`). The ceremonies go through the browser's own WebAuthn JSON helpers
  (`lib/webauthn.ts`); a browser without them gets no passkeys.
- **Connecting apps:** an MCP client that signs in through OAuth sends its user's browser to
  `/connect?request=<id>` (`pages/ConnectPage.tsx`), outside the app's shell; someone not signed in signs in
  first and is brought back (`afterSignIn` in `lib/routes.ts`, by router state, which no link can set). The
  page shows what asks (the name it gives itself, as its own claim, the host it sends the browser back to, and
  its ID) and the user's shelves, each offering up to what the user may do there (`permissionWithin` in
  `lib/access.ts`), and approves or denies through the server's OAuth endpoints, then goes back to the app.
  Those endpoints are the auth library's, outside the API description, so `services/connectionService.ts`
  writes their types out, and a server test holds them to the server's answers. Settings lists the connected
  apps, with the shelves each reaches, and disconnects one (`components/ConnectedAppsSection.tsx`).
- **Files:** uploads up to 8 MiB go in one request, larger ones as a resumable upload in 8 MiB chunks
  (`services/uploadService.ts`), each body through XMLHttpRequest (`authorizedUpload` in `services/apiClient.ts`),
  which tells of its bytes as they go out. They go through one queue (`services/uploadQueue.ts`), which goes on
  as its page is left, until a reload or the end of the session (`contexts/UploadHost.tsx`). Each shows as a row
  among the files of the folder it goes into, in their order by name, as it is queued: once picked or dropped,
  or, into an encrypted folder whose password is not kept, once that is given (`components/UploadRow.tsx`,
  merged in by `lib/uploadRows.ts`). The row says it is waiting, encrypting, how much is sent with a bar where a
  file's size is (on a phone too), then finishing. Until all is sent, Cancel takes the row away at once and the
  next upload goes on; one cancelled as it is encrypted finishes encrypting behind it and then sends nothing, and
  a replace cancelled is not offered again. Done, the file it was stored as is put into the folder's cached
  listing, a read of that already under way cancelled first so it cannot land without it, and its row is then
  that file's (`listStoredFile` in `hooks/useShelfQueries.ts`). The app orders a folder's folders, and its files
  with the uploads among them, by name itself (`folderRows` in `lib/uploadRows.ts`): uploads and a file put into
  the cached listing are not in the server's order, and one compare for all of them keeps any row from moving as
  they come and go. A folder's list of uploads (`lib/uploadStore.ts`) changes only as one is added or removed or
  replaces a file, and each row is drawn again alone as its upload moves on. A file whose name is taken is
  replaced only when asked, from Replace on its row, which then takes the place of the file there; a replace
  whose password is not given or that fails is offered again. A taken name and a failure stay on their row,
  with the reason, until Dismiss; in a folder not shown, or hidden by a search, they are also told in a toast.
  Nothing is sent once the folder is gone from its path or not encrypted as it was read, and a password not
  given ends the rest of what was uploaded together. A file the browser has no type for is sent without one, so
  the server types it by its name. "Share…" in a file's or a plain folder's menu (`components/ShareDialog.tsx`)
  asks how the link opens, a page in ByteShelf or just the file (a folder's is always a page), and how long it
  works (an hour, a day or 7 days), then makes it and copies it, for someone without access; where the browser
  offers no clipboard (plain HTTP), the toast shows it to copy by hand. A shelf's settings show
  everyone a Links tab listing the share and upload links that have not run out (their own, or every one
  for someone who may change the shelf's files) and revoking them; only admins see the other tabs.
  A file's row shows its thumbnail where its listing says a plugin made one (`components/FileThumbnail.tsx`,
  loaded as the row comes into view), else its type's icon.
  A folder's rows select as in Finder (`hooks/useSelection.ts`): a click selects one, Cmd or Ctrl
  adds or takes one away, Shift selects a range, Space toggles the focused row, Cmd or Ctrl+A selects
  them all, and Escape or a click in empty space clears it; a double-click or Enter opens a row, a file in
  the preview when a viewer takes it and this browser can show it there, or a plugin still loading may, and
  else in a new tab. While any are selected, a bar over the search row (the top bar, on a phone) downloads, moves or deletes
  them. A selection belongs to its folder, and a row that leaves the list leaves it for good.
  A row, or the selection it is in, moves by dragging it onto a folder's row or breadcrumb crumb
  (`hooks/useEntryDragAndDrop.ts`, dnd-kit on pointer events, so it never meets the browser's own
  drag events that dropping files to upload uses). A toast that names a file cuts a long name in the
  middle (`components/MiddleTruncatedName.tsx`).
- **Preview** (`components/preview/FilePreview.tsx`): a file over the page in the viewer that takes its
  type, its place in the URL (`?preview=<file id>`, `hooks/usePreviewParam.ts`), so Back closes it and a
  reload keeps it. Previous, next and the arrow keys, unless the viewer takes them, as a player's seek bar does,
  go through the files a viewer takes, in the order of the listing or the search's results
  (`hooks/useShelfPreview.ts`; past the last result so far, next fetches the pages that follow until one holds a
  file a viewer takes); a file outside them, as after a reload of a search, is previewed alone. A preview whose file is gone closes with a toast. In the trash
  (`hooks/useTrashPreview.ts`) it is of the one file a file deletion took, by the deletion's id, without
  neighbours; Open shows it there whatever its type, saying so of one no viewer takes. A viewer also gets what
  plugins made from the file and from the two beside it (`lib/derived/derivedReader.ts`), which an `<img>`
  loads by its address, or from a blob where the page cannot keep the session's cookie. `FilePreview` shows
  any file a viewer takes; on a shelf, `LiveFilePreview` adds the live file's Details and the plugins' actions
  menu, which a share page and the trash have none of. What a viewer is given, the same over a page and as a
  file link's page, is `hooks/useViewerStage.ts`, drawn by `components/preview/StagedFile.tsx`.
  - *Viewers* (`components/preview/viewers/`) are `{ id, mediaTypes, extensions, component, unavailable?, clearOfBars? }`,
    held by a registry that never changes (`lib/preview/viewerRegistry.ts`) and is read through
    `hooks/useViewers.ts` alone: the built-in ones, listed in `BUILT_IN_VIEWERS` (`viewers/index.ts`), and
    those of the plugins loaded so far. A preview waits for plugins still loading, at most 3 seconds
    (`usePluginsAwaited`), and until they are loaded a file that no viewer shows in this browser opens in the
    preview, not in a tab: one of theirs may. An exact type beats a family (`image/*`), a plugin's viewer a
    built-in one, and the first plugin by id the next; extensions count only for a file stored as
    `application/octet-stream`. A viewer may leave a file to the next in that order through its `Fallback`
    (`components/preview/ViewerChain.tsx`). The built-in ones render nothing as HTML: HTML shows as its source, and SVG
    through an `<img>`, where its scripts do not run. Text shows its first 1 MiB, decoded as a tab would; an
    image zooms with the wheel, a pinch, a click or a double tap and moves with a drag (`hooks/useZoom.ts`, which
    plugins have too). The preview is the whole screen, on black, its controls in bars over the file
    that fade after 2 seconds of no clicks or mouse moves and show or hide at a tap (`hooks/useFadingControls.ts`);
    a swipe across moves on and one down closes it (`hooks/useSwipe.ts`, by the rule in `lib/preview/swipe.ts`),
    unless it starts on what moves with a drag of its own that way: a player, a field, a row that scrolls sideways,
    a pane scrolled from its top, or an element marked `DRAGS_ITSELF`, as an image is while zoomed in, whose drag
    swipes once it goes on past where the image stops at its edge (`ZoomedSwipe`). While it is open a pull down
    does not reload the page (`hooks/useNoPullToRefresh.ts`), and a click with the mouse beside an image that zooms
    closes it (`BackdropClick`). On a phone, narrower than Tailwind's `sm` (`lib/screens.ts`, which
    `tailwind.config.js` reads too), the bars' buttons are larger and the bars stand further from the edges. A
    viewer that is `clearOfBars` is drawn between the bars. A viewer's own controls, as a player's, go in a pill
    of the bottom bar (`PreviewControls`, a portal into `FloatingBars`' slot, marked `DRAGS_ITSELF` while it holds
    any). What a preview gives its viewer is made in one place (`useViewerPreviewHost`, `lib/preview/viewerPreview.ts`):
    that slot; the keys the preview hears as the overlay on top, offered to the viewer's handlers before its own
    (`usePreviewKeys`), but those typed into a field or taken already; and full screen of the whole page while it is
    open, so that the menus and dialogs drawn outside it show too, which closing it leaves (`usePreviewFullScreen`).
  - *Contents* reach a viewer through a `ContentReader` (`lib/content/contentReader.ts`): `url()`, `blob()`
    and `range()`, whatever they come from. A blob-backed file (`isBlobBacked`) is read whole into the page
    first (`lib/preview/fileContents.ts`), over 100 MiB only once Load, Download or Open in new tab is
    pressed, and let go as the preview moves on. It is read and unlocked once for the preview and for a
    Download or Open in new tab, which goes on as the preview moves on. Its URL is a blob: one of its own
    type only where a tab may show that (`elementUrl` in `lib/localBlobs.ts`): the browser's own "Open image
    in new tab" would run a blob: SVG as the app. An image, text, XML or JSON type gets a data: URL instead,
    any other a blob: one of untyped bytes. What the page reads itself goes past the browser's cache, so
    nothing of it is left there, and a cached part is never taken for the whole of contents swapped since
    (`requestBytes` in `services/contentService.ts`). What no preview shows is read once something asks: a
    file action's reader (`openableReader.ts`) asks for a locked file's password then, a folder viewer's
    (`lockableReader.ts`) asks for none and fails with a `LockedError` until it is told to unlock.
  - *A viewer that cannot:* one that throws while rendering is caught and Download offered. A file that
    could not be read says why, and an image, video or recording the browser cannot decode says so, each
    with Try again: a connection lost as the browser loaded it reads as either. A viewer that cannot show
    files in this browser says why (`unavailable`), and the next that takes the type shows them. With none
    left, as for a PDF where the browser shows none inside a page, the file's row opens it in a tab; reached
    otherwise, its preview says why, with Open in new tab and Download.
- **Opening and saving** (`components/fileOpening.tsx`): an unencrypted file opens or saves by navigating to
  `/api/open/...`, where the session's token rides in a cookie the server sets at sign-in and renewal
  (a plain navigation cannot send the header), so no public link is made. The session is renewed
  first when its token is about to run out, since the cookie lives as long as it, or when the
  session holds no record that the server set that cookie. A browser keeps that `Secure` cookie only over HTTPS or on
  localhost, so elsewhere (plain HTTP) the file is read with the token and shown or saved from a
  local blob as an encrypted one is, which holds it whole in memory. One rule picks the way for opening,
  saving and previewing alike, `isBlobBacked` (encrypted, or not `isSecureContext`), in
  `services/contentService.ts`. "Open in new tab" is offered only for what a tab shows (`opensInTab`). The
  same opening serves a file in the trash: a `ContentSource` says whether a file is read live or from one
  deletion (`deletedContent`), and which encrypted folder's password opens it: for a live file the one at
  its path, for a deleted one the folder it was stored in, as the deletion's listing names it. The Trash
  page's Download, and its preview's Download and Open in new tab, go through it; a deleted folder downloads
  whole from the CLI or an agent.
- **Encryption** (`hooks/useEncryption.tsx`, `services/shelfPasswords.ts`, `hooks/usePasswordPrompt.tsx`,
  `lib/encryption/`): a file's or folder's menu encrypts it with a password, typed twice and then a warning
  that a lost one cannot be recovered; typage encrypts in the browser at age's work factor, about a second a
  file, and the file's contents are swapped in place: it keeps its id, and the server's plain contents are
  gone at once, never to the trash (a browser that showed them may keep them in its own cache). A file
  changed since it was read is refused and left as it is. Inside an encrypted folder, a file is encrypted
  with the folder's password and a folder cannot be encrypted on its own; files uploaded into one are
  encrypted with its password, and a file stored over one with a password of its own is encrypted with that
  one: what is uploaded and what a plugin's folder viewer stores go by one rule, `StoreFile`
  (`services/fileStoring.ts`), which looks the folder up each time, and the file when it may store over one. A
  folder holding a file encrypted with another password is refused before anything changes. Removing a
  folder's encryption lets plain files in again and decrypts every file under it. A file that fails is named
  and the rest go on; a folder's menu offers Encrypt or Remove encryption again while its files show the run
  unfinished, and that finishes it. An encrypted file is read with the
  token and decrypted here, never through a link, and shown in the preview; one no viewer takes, or opened
  in a tab, is shown from a local blob: in a tab for images, PDFs, plain text, audio and video, saved for
  every other type, since a blob runs as the app. Opening one asks for its password; reached by previous,
  next or a reload it shows Unlock instead. Reading a file asks for no password and
  answers that it is locked; unlocking it asks, and answers the contents (`Decryption` in
  `services/fileReading.ts`). A password is asked for once and kept in the tab's `sessionStorage` (an
  encrypted folder's under the folder), taken out of any tab the app opens, and forgotten on sign-in, as the
  session ends, and when the app starts with none (a tab the browser restores after a sign-out). A plain
  folder's Remove encryption leaves out the files of an encrypted folder below it, which has its own.
- **Pages and layout:** a shelf's settings are tabs that are routes, `/shelves/:shelf/settings/:tab`
  (`SHELF_SETTINGS_TABS` in `lib/shelfPaths.ts` lists them; the page picks the tab from the route and
  sends any other to the first tab the user sees: General for an admin, Links for anyone else).
  `components/KnownRole.tsx` holds back a page that differs for admins until the signed-in user is
  known, and says why when that fails, rather than treating them as no admin. Below the `md` width the sidebar becomes a drawer behind a top bar, and
  a page puts its own controls in that bar through `MobileTopBarActions`, or covers it with
  `MobileTopBarOverlay` (`components/layout/MobileTopBar.tsx`).
- **Share pages** (`pages/SharePage.tsx`, `components/share/`): `/s/:code`, outside the signed-in app, is what a
  link that opens as a page shows to anyone who holds it. It reads through `/api/shares/{code}` alone, with no
  token (`services/shareService.ts`, `sharedContent` in `services/contentService.ts`), and loads the plugins
  the link's own list names (`/api/shares/{code}/plugins`, provided as `PluginListOf` in
  `hooks/usePluginHost.ts`). Its viewers read what plugins found in a file's contents through the link
  (`/api/shares/{code}/documents`, provided as `DocumentsOf` in `hooks/usePluginDocuments.ts`). A file link's
  page shows the file in the viewer the preview uses (`components/preview/PreviewContent.tsx`); a folder
  link's lists the folder by path below the shared one (`?path=`) in the rows a shelf's listing has
  (`components/EntryRow.tsx`), a typed folder as a plain one, and opens a file in the preview with nothing but
  viewing and saving.
- **Plugins:** once signed in, or on a share page through the link's list, the app loads the server's plugins into the page
  (`lib/plugins/pluginHost.ts`, followed with `hooks/usePluginHost.ts`), each failing alone. What they
  import as `@byteshelf/plugin` is `src/plugin/index.ts`, and what their tests import as `@byteshelf/plugin/testing`
  is `src/plugin/testing.ts`, which only tests resolve (`build/testPlugin.ts`). `build/pluginBuildHost.ts`
  says what plugins share with the app and what their builds refuse, for
  [@easyreasy/plugin-build](https://github.com/AdamTovatt/easy-reasy/tree/master/EasyReasy.Plugins.Build). That
  package makes each shared module an entry of the build, named in `index.html`'s import map, and in the dev
  server too. `build/buildPlugin.ts` builds the plugins in [plugins](../plugins/README.md) with it. What they may
  use is a promise: breaking what a release holds of it raises `PluginApi.Version` on the server
  ([Plugins](../ByteShelf.Server/Plugins/Plugins.md), Versions). A plugin adds viewers to the preview and
  actions to the menus of live files: in a listing, a search's results and the preview, an encrypted
  file's too, whose password is asked for once the action reads it (`hooks/useFileActions.tsx`), and reads
  its documents about files with `hooks/usePluginDocuments.ts`, for which its viewers and dialogs are drawn
  in a `PluginIdentity` and under `DocumentsOf`, the source they are read from: a shelf, of its live files,
  where it writes them too; a share link, which serves the documents about contents alone and takes no
  writes; or none, in the trash, where nothing is read. It may also add folder types, found by a folder's
  name alone (`lib/plugins/folderTypeLookup.ts`), whose viewers get the folder's contents
  (`lib/plugins/folderContents.ts`). Each viewer, icon, menu item and dialog is drawn in an error
  boundary. What throws as it goes is for the `CleanupBoundary` around the page, a folder in it, and the
  dialogs shown by code.
- **Folders of a plugin's type** (`hooks/useFolderView.ts`, `components/TypedFolder.tsx`) open in its viewer,
  which has everything under the breadcrumbs, in a column that fills the page; their rows have its icon. "Show
  contents", in the row's menu and the page's, shows the listing instead (`?view=contents`), whose menu offers
  the viewer again ("Show as …"). A folder whose name may have a type waits for plugins still loading, at most
  3 seconds once for each visit to a shelf. One whose plugin loads later keeps its listing, and one whose
  viewer throws shows it; the listing then offers the viewer too, and the folder opens in it when it is next
  opened from somewhere else. The viewer, its contents and its lock are of one folder at one path, encrypted
  one way (`folderKey` in `lib/openFolder.ts`). An encrypted one asks for its password as it opens
  (`hooks/useFolderLock.ts`); cancelled, its listing shows, with Unlock. A file the viewer opens is previewed
  alone, and a file dropped on it, which it does not take, is refused. What goes on with a shelf's files
  (such as file actions) goes on from a listing to a viewer and back (`hooks/useShelfWork.ts`).
- **Live updates:** `hooks/useInvalidationStream.ts` holds the server's event stream open and
  refetches what each event makes stale (`lib/invalidationMap.ts`), so a change made elsewhere shows up
  within about a second, and a thumbnail within about 5. A test checks the map covers every resource the server publishes. The
  exceptions are the Replication page's status, polled every 5 seconds, as a replica's lag changes
  without anything being published, a promotion and a change of someone's role, which a shelf's `onReplica`
  and `permission` show once it is next read, and the plugins, which change only with a restart of the server,
  but for what is wrong with a reader: they are read at sign-in, and again once that is stale as a shelf, a
  preview or Settings opens.
