using ByteShelf.Server.Connections.Models;
using ByteShelf.Server.Connections.Services;
using ByteShelf.Server.Replication.Controllers;
using ByteShelf.Server.Shared.Auth;
using ByteShelfCommon;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ByteShelf.Server.Connections.Controllers
{
    /// <summary>
    /// The signed-in user's connected apps: the MCP clients they approved through OAuth. Only a user's own
    /// session reaches it, never a connection's token.
    /// </summary>
    [ApiController]
    [Route("api/users/me/connections")]
    [Authorize]
    public class ConnectionsController : ControllerBase
    {
        private readonly ConnectionService _connectionService;

        public ConnectionsController(ConnectionService connectionService)
        {
            _connectionService = connectionService;
        }

        /// <summary>The signed-in user's connected apps that work, newest first.</summary>
        [HttpGet]
        [ProducesResponseType(typeof(List<ConnectedApp>), 200)]
        public async Task<IActionResult> List()
        {
            return Ok(await _connectionService.ListAsync(HttpContext.GetUserGuid()));
        }

        /// <summary>
        /// Ends one of the signed-in user's connected apps at once: its tokens stop working, and the links it
        /// made with them. Connections are this server's own, so a replica ends its own.
        /// </summary>
        [HttpDelete("{connectionId:guid}")]
        [AllowedOnReplica]
        [ProducesResponseType(204)]
        [ProducesResponseType(typeof(ErrorResponse), 404)]
        public async Task<IActionResult> End(Guid connectionId)
        {
            await _connectionService.EndAsync(HttpContext.GetUserGuid(), connectionId);
            return NoContent();
        }
    }
}
