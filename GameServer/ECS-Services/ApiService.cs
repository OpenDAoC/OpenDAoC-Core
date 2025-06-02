using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using ECS.Debug;
using Microsoft.AspNetCore.Http;

namespace DOL.GS.API
{
    /// <summary>
    /// Service that processes API requests through the gameloop using Task Parallel Library
    /// </summary>
    public static class ApiService
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        private const string SERVICE_NAME = nameof(ApiService);

        // TPL dataflow buffer for pending API requests
        private static ConcurrentQueue<ApiRequest> _pendingRequests = new ConcurrentQueue<ApiRequest>();
        private static int _pendingRequestCount = 0;

        // Maximum number of requests to process per tick to prevent overwhelming the gameloop
        private const int MAX_REQUESTS_PER_TICK = 100;

        // Maximum time in milliseconds that a single request can take before being deferred to the next tick
        private const int MAX_REQUEST_TIME_MS = 50;

        // Global cancellation token source for shutdown scenarios
        private static CancellationTokenSource _globalCts = new CancellationTokenSource();

        /// <summary>
        /// Processes API requests in the gameloop using TPL
        /// </summary>
        public static void Tick()
        {
            GameLoop.CurrentServiceTick = SERVICE_NAME;
            Diagnostics.StartPerfCounter(SERVICE_NAME);

            int requestCount = Math.Min(Interlocked.Exchange(ref _pendingRequestCount, 0), MAX_REQUESTS_PER_TICK);

            if (requestCount > 0 && log.IsDebugEnabled)
            {
                log.Debug($"Processing up to {requestCount} API requests in this tick");
            }

            var stopwatch = new Stopwatch();
            stopwatch.Start();
            int processedCount = 0;
            int deferredCount = 0;

            // Create a list to hold all the requests we'll process in this batch
            var batchRequests = new List<ApiRequest>(requestCount);
            var deferredRequests = new List<ApiRequest>();
            
            // Dequeue all requests for this batch at once to minimize time in the queue
            for (int i = 0; i < requestCount; i++)
            {
                if (!_pendingRequests.TryDequeue(out ApiRequest request))
                    break;
                    
                // Check if this request has been waiting too long
                if (request.IsExpired())
                {
                    request.CompleteWithTimeout();
                    processedCount++;
                    continue;
                }
                
                batchRequests.Add(request);
            }
            
            if (batchRequests.Count == 0)
                return; // Nothing to process
                
            // Process all requests in parallel with a shared timeout
            Task[] tasks = new Task[batchRequests.Count];
                
            // Create a single cancellation token for the entire batch
            // This is more efficient than creating one per request
            using (var batchTimeoutCts = new CancellationTokenSource(MAX_REQUEST_TIME_MS))
            using (var batchCts = CancellationTokenSource.CreateLinkedTokenSource(_globalCts.Token, batchTimeoutCts.Token))
            {
                var cancellationToken = batchCts.Token;
                
                for (int i = 0; i < batchRequests.Count; i++)
                {
                    var request = batchRequests[i];
                    var requestIndex = i; // Capture for closure
                    
                    // Start processing each request
                    tasks[i] = Task.Run(async () =>
                    {
                        try 
                        {
                            bool completed = await ProcessRequestAsync(request, cancellationToken);
                            if (!completed)
                            {
                                lock (deferredRequests)
                                {
                                    deferredRequests.Add(request);
                                }
                            }
                            else
                            {
                                Interlocked.Increment(ref processedCount);
                            }
                        }
                        catch (Exception ex) when (!(ex is OperationCanceledException))
                        {
                            if (log.IsErrorEnabled)
                                log.Error($"Error processing API request: {ex}");
                                
                            // Complete with error but count as processed
                            request.CompleteWithError(ex);
                            Interlocked.Increment(ref processedCount);
                        }
                    }, cancellationToken);
                }
            }

            // Wait for all tasks to complete, but with a timeout for the whole batch
            try
            {
                Task.WaitAll(tasks, MAX_REQUEST_TIME_MS);
            }
            catch (AggregateException ae)
            {
                foreach (var ex in ae.InnerExceptions)
                {
                    // Only log non-cancellation exceptions
                    if (!(ex is OperationCanceledException) && log.IsErrorEnabled)
                        log.Error($"Error in API request batch processing: {ex}");
                }
            }
            catch (Exception e)
            {
                if (log.IsErrorEnabled)
                    log.Error($"Unexpected error in API batch processing: {e}");
            }

            // Re-queue any deferred requests
            foreach (var request in deferredRequests)
            {
                _pendingRequests.Enqueue(request);
                deferredCount++;
            }

            // If we still have pending requests after processing the maximum, add them back to the count
            int remainingRequests = _pendingRequests.Count;
            if (remainingRequests > 0)
            {
                Interlocked.Add(ref _pendingRequestCount, remainingRequests);
                if (log.IsDebugEnabled)
                    log.Debug($"Processed {processedCount}, deferred {deferredCount} during tick, {remainingRequests} total requests pending for next tick");
            }
            else if (processedCount > 0 && log.IsDebugEnabled)
            {
                log.Debug($"Processed {processedCount} API requests in {stopwatch.ElapsedMilliseconds}ms");
            }

            stopwatch.Stop();
            Diagnostics.StopPerfCounter(SERVICE_NAME);
        }

        /// <summary>
        /// Process a single API request asynchronously with TPL
        /// </summary>
        /// <param name="request">The API request to process</param>
        /// <param name="cancellationToken">Token to cancel processing if it takes too long</param>
        /// <returns>Task that resolves to true if completed, false if deferred</returns>
        private static async Task<bool> ProcessRequestAsync(ApiRequest request, CancellationToken cancellationToken)
        {
            try
            {
                // Execute the handler with cancellation support
                await request.ExecuteHandlerWithCancellation(cancellationToken);
                return true;
            }
            catch (OperationCanceledException)
            {
                // Request was cancelled due to timeout, defer it
                return false;
            }
            catch (Exception ex)
            {
                if (log.IsErrorEnabled)
                    log.Error($"Error processing API request: {ex}");

                // Complete the request with an error response
                request.CompleteWithError(ex);
                return true;
            }
        }

        /// <summary>
        /// Enqueues an API request to be processed in the gameloop
        /// </summary>
        /// <param name="context">The HTTP context of the request</param>
        /// <param name="handler">The function that handles the request</param>
        /// <returns>A task that completes when the request is processed</returns>
        public static Task EnqueueRequest(HttpContext context, Func<HttpContext, Task> handler)
        {
            var request = new ApiRequest(context, handler);
            _pendingRequests.Enqueue(request);
            Interlocked.Increment(ref _pendingRequestCount);
            return request.CompletionTask;
        }

        /// <summary>
        /// Enqueues an API request with cancellation support
        /// </summary>
        /// <param name="context">The HTTP context of the request</param>
        /// <param name="handler">The function that handles the request with cancellation support</param>
        /// <returns>A task that completes when the request is processed</returns>
        public static Task EnqueueRequest(HttpContext context, Func<HttpContext, CancellationToken, Task> handler)
        {
            var request = new ApiRequest(context, handler);
            _pendingRequests.Enqueue(request);
            Interlocked.Increment(ref _pendingRequestCount);
            return request.CompletionTask;
        }

        /// <summary>
        /// Shutdown the API service gracefully
        /// </summary>
        public static void Shutdown()
        {
            // Signal cancellation to all pending requests
            _globalCts.Cancel();
            
            // Create a new CTS for future requests if the service is restarted
            _globalCts = new CancellationTokenSource();
        }

        /// <summary>
        /// Represents an API request to be processed in the gameloop
        /// </summary>
        private class ApiRequest
        {
            private readonly HttpContext _context;
            private readonly Func<HttpContext, Task> _handler;
            private readonly Func<HttpContext, CancellationToken, Task> _handlerWithCancellation;
            private readonly TaskCompletionSource<bool> _completionSource;
            private readonly DateTime _createdTime;
            private readonly TimeSpan _timeout = TimeSpan.FromSeconds(30); // Request timeout

            public Task CompletionTask => _completionSource.Task;

            public ApiRequest(HttpContext context, Func<HttpContext, Task> handler)
            {
                _context = context;
                _handler = handler;
                _handlerWithCancellation = null;
                _completionSource = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _createdTime = DateTime.UtcNow;
            }

            public ApiRequest(HttpContext context, Func<HttpContext, CancellationToken, Task> handler)
            {
                _context = context;
                _handler = null;
                _handlerWithCancellation = handler;
                _completionSource = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _createdTime = DateTime.UtcNow;
            }

            /// <summary>
            /// Checks if the request has been waiting too long and should be timed out
            /// </summary>
            public bool IsExpired()
            {
                return DateTime.UtcNow - _createdTime > _timeout;
            }

            /// <summary>
            /// Executes the request handler
            /// </summary>
            /// <returns>A task representing the execution</returns>
            public Task ExecuteHandler()
            {
                try
                {
                    if (_handler == null)
                    {
                        // Use the cancellation-aware handler with a dummy token
                        return ExecuteHandlerWithCancellation(CancellationToken.None);
                    }

                    var task = _handler(_context);
                    return ProcessTaskResult(task);
                }
                catch (Exception ex)
                {
                    _completionSource.TrySetException(ex);
                    return Task.FromException(ex);
                }
            }

            /// <summary>
            /// Executes the request handler with cancellation support
            /// </summary>
            /// <param name="cancellationToken">Token to cancel the operation</param>
            /// <returns>A task representing the execution</returns>
            public async Task ExecuteHandlerWithCancellation(CancellationToken cancellationToken)
            {
                try
                {
                    Task task;
                    
                    if (_handlerWithCancellation != null)
                    {
                        // Use the cancellation-aware handler
                        task = _handlerWithCancellation(_context, cancellationToken);
                    }
                    else if (_handler != null)
                    {
                        // Use the regular handler
                        task = _handler(_context);
                    }
                    else
                    {
                        throw new InvalidOperationException("No handler available for API request");
                    }

                    // Create a task that will complete when either the handler completes or cancellation is requested
                    var completedTask = await Task.WhenAny(task, Task.Delay(-1, cancellationToken));
                    
                    if (completedTask == task)
                    {
                        // Handler completed normally
                        await ProcessTaskResult(task);
                    }
                    else
                    {
                        // Cancellation was requested
                        throw new OperationCanceledException(cancellationToken);
                    }
                }
                catch (Exception ex)
                {
                    if (ex is OperationCanceledException oce && oce.CancellationToken == cancellationToken)
                    {
                        // Propagate cancellation
                        throw;
                    }
                    
                    _completionSource.TrySetException(ex);
                    throw;
                }
            }

            /// <summary>
            /// Process the result of a task and update the completion source accordingly
            /// </summary>
            private async Task ProcessTaskResult(Task task)
            {
                try
                {
                    await task.ConfigureAwait(false);
                    _completionSource.TrySetResult(true);
                }
                catch (Exception ex)
                {
                    _completionSource.TrySetException(ex);
                    throw;
                }
            }

            /// <summary>
            /// Completes the request with an error
            /// </summary>
            public void CompleteWithError(Exception exception)
            {
                _completionSource.TrySetException(exception);
            }

            /// <summary>
            /// Completes the request with a timeout error
            /// </summary>
            public void CompleteWithTimeout()
            {
                _completionSource.TrySetException(new TimeoutException($"API request timed out after {_timeout.TotalSeconds} seconds"));
            }
        }
    }
}