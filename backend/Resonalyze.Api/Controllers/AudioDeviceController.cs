using System;
using System.Collections.Generic;
using Microsoft.AspNetCore.Mvc;
using PortAudioSharp;

namespace Resonalyze.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AudioDeviceController : ControllerBase
    {
        private static readonly object _paLock = new object();

        [HttpGet("devices")]
        public IActionResult GetDevices([FromQuery] bool refresh = false)
        {
            try
            {
                lock (_paLock)
                {
                    if (refresh)
                    {
                        try { PortAudio.Terminate(); } catch { }
                        try { PortAudio.Initialize(); } catch { }
                    }
                    
                    int deviceCount = PortAudio.DeviceCount;
                    var inputs = new List<object>();
                    var outputs = new List<object>();
                    int defaultIn = PortAudio.DefaultInputDevice;
                    int defaultOut = PortAudio.DefaultOutputDevice;

                    for (int i = 0; i < deviceCount; i++)
                    {
                        var info = PortAudio.GetDeviceInfo(i);
                        if (info.maxInputChannels > 0)
                        {
                            inputs.Add(new { id = i, name = info.name, maxChannels = info.maxInputChannels, isDefault = (i == defaultIn) });
                        }
                        if (info.maxOutputChannels > 0)
                        {
                            outputs.Add(new { id = i, name = info.name, maxChannels = info.maxOutputChannels, isDefault = (i == defaultOut) });
                        }
                    }
                    
                    return Ok(new { success = true, inputs = inputs, outputs = outputs });
                }
            }
            catch (Exception ex)
            {
                return StatusCode(500, ex.Message);
            }
        }
    }
}
