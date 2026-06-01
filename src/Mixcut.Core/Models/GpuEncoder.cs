using Mixcut.Core.Enums;

namespace Mixcut.Core.Models;

public enum GpuEncoderType
{
    None,
    Nvenc,
    Qsv,
    Amf,
    Cpu
}

public sealed record GpuEncoder(GpuEncoderType Type, string CodecName, VideoCodec VideoCodec)
{
    public string DisplayName
    {
        get
        {
            var vendor = Type switch
            {
                GpuEncoderType.Nvenc => "NVIDIA NVENC",
                GpuEncoderType.Qsv => "Intel QSV",
                GpuEncoderType.Amf => "AMD AMF",
                GpuEncoderType.Cpu => "CPU",
                _ => "Unknown"
            };
            var codec = VideoCodec == VideoCodec.H265 ? "H.265" : "H.264";
            return Type == GpuEncoderType.Cpu ? $"CPU (libx264)" : $"{vendor} {codec}";
        }
    }
}
