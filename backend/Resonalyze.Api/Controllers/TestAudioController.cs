using Microsoft.AspNetCore.Mvc;
using PortAudioSharp;
namespace Resonalyze.Api.Controllers {
    [ApiController]
    [Route("api/[controller]")]
    public class TestAudioController : ControllerBase {
        [HttpGet]
        public IActionResult Get() {
            try { PortAudio.Initialize(); } catch {}
            var info = PortAudio.GetDeviceInfo(1); // SSL 2 Mk II
            return Ok(new { name = info.name, defaultSampleRate = info.defaultSampleRate });
        }
    }
}
