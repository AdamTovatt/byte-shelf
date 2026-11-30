using ByteShelf.Server.Access.Models;
using ByteShelf.Server.Shared.Auth;
using ByteShelf.Server.Storage.Models;
using Microsoft.AspNetCore.Mvc;

namespace ByteShelf.Server.Access.Controllers
{
    /// <summary>A controller under <c>api/shelves/{shelf}</c>, whose actions carry <see cref="ShelfAccessAttribute"/>.</summary>
    public abstract class ShelfControllerBase : ControllerBase
    {
        /// <summary>Where a shelf's entries are, <c>{shelf}</c> its name; MCP's instructions name it in their curl commands.</summary>
        public const string ShelfRoute = "api/shelves/{shelf}";

        /// <summary>Where a shelf's entries are read with the token in a cookie, by what a browser loads by itself (<see cref="AuthSetup.CookieTokenPath"/>).</summary>
        public const string OpenShelfRoute = AuthSetup.CookieTokenPath + "/{shelf}";

        /// <summary>The caller's access to the shelf in the route.</summary>
        protected ShelfAccess Access => HttpContext.GetShelfAccess();

        /// <summary>The shelf in the route.</summary>
        protected Shelf Shelf => Access.Shelf;
    }
}
