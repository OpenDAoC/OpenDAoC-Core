using System;
using System.IO;
using System.IO.Pipelines;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace ECS.Debug
{
    /// <summary>
    /// Counts the bytes an API route writes, while /diag perf runs, so the report shows which replies
    /// are big (the bot economy and quest replies were found by an allocation trace instead).
    /// </summary>
    internal sealed class ResponseByteCounter
    {
        private readonly HttpContext _context;
        private readonly IHttpResponseBodyFeature _original;
        private readonly CountingStream _counting;
        private readonly StreamResponseBodyFeature _feature;

        private ResponseByteCounter(HttpContext context, IHttpResponseBodyFeature original)
        {
            _context = context;
            _original = original;
            _counting = new CountingStream(original.Stream);
            _feature = new StreamResponseBodyFeature(_counting, original);
            context.Features.Set<IHttpResponseBodyFeature>(_feature);
        }

        public long Bytes => _counting.Bytes;

        /// <summary>Null when the response has no body feature to wrap.</summary>
        public static ResponseByteCounter Attach(HttpContext context)
        {
            IHttpResponseBodyFeature original = context.Features.Get<IHttpResponseBodyFeature>();
            return original == null ? null : new ResponseByteCounter(context, original);
        }

        /// <summary>Flushes what the route left buffered and puts the original body back.</summary>
        public async Task DetachAsync()
        {
            try
            {
                await _feature.Writer.FlushAsync();
            }
            finally
            {
                _context.Features.Set(_original);
            }
        }

        private sealed class CountingStream(Stream inner) : Stream
        {
            private long _bytes;
            public long Bytes => Interlocked.Read(ref _bytes);

            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

            public override void Flush() => inner.Flush();
            public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count)
            {
                Interlocked.Add(ref _bytes, count);
                inner.Write(buffer, offset, count);
            }

            public override void Write(ReadOnlySpan<byte> buffer)
            {
                Interlocked.Add(ref _bytes, buffer.Length);
                inner.Write(buffer);
            }

            public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            {
                Interlocked.Add(ref _bytes, count);
                return inner.WriteAsync(buffer, offset, count, cancellationToken);
            }

            public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            {
                Interlocked.Add(ref _bytes, buffer.Length);
                return inner.WriteAsync(buffer, cancellationToken);
            }
        }
    }
}
