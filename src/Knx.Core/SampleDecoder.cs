using Knx.Core.Contracts;

namespace Knx.Core;

public static class SampleDecoder
{
    public static Frame Decode(Capture capture) => FrameDecoder.Decode(capture);
}
