using System;

namespace ArTable.Core.Protocol
{
    /// <summary>A message that is not valid JSON or does not match the protocol.</summary>
    public class ProtocolException : Exception
    {
        public ProtocolException(string message) : base(message) { }
        public ProtocolException(string message, Exception inner) : base(message, inner) { }
    }
}
