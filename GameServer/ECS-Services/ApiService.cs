using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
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

        static Stopwatch stopwatch = new Stopwatch();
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

            stopwatch.Restart();
            int processedCount = 0;
            int deferredCount = 0;

            // Create a list to hold all the requests we'll process in this batch
            var batchRequests = new List<ApiRequest>(requestCount);
            var deferredRequests = new ConcurrentBag<ApiRequest>();
            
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
                
            // Create a single cancellation token for the entire batch
            // This is more efficient than creating one per request
            using (var batchTimeoutCts = new CancellationTokenSource(MAX_REQUEST_TIME_MS))
            using (var batchCts = CancellationTokenSource.CreateLinkedTokenSource(_globalCts.Token, batchTimeoutCts.Token))
            {
                var cancellationToken = batchCts.Token;
                
                try
                {
                    // Create a list to store tasks for each request
                    var tasks = new ConcurrentBag<Task>();
                    
                    // Configure parallel options
                    var parallelOptions = new ParallelOptions
                    {
                        MaxDegreeOfParallelism = Environment.ProcessorCount,
                        CancellationToken = cancellationToken
                    };
                    
                    // Use Parallel.ForEach as requested
                    Parallel.ForEach(batchRequests, parallelOptions, (request) =>
                    {
                        // Create a task for this request and add it to our collection
                        var requestTask = Task.Run(async () =>
                        {
                            try
                            {
                                bool completed = await ProcessRequestAsync(request, cancellationToken);
                                if (!completed)
                                {
                                    deferredRequests.Add(request);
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
                        
                        tasks.Add(requestTask);
                    });
                    
                    // Wait for all tasks to complete with a timeout
                    if (!Task.WaitAll(tasks.ToArray(), MAX_REQUEST_TIME_MS, cancellationToken))
                    {
                        if (log.IsDebugEnabled)
                            log.Debug("Some API requests did not complete within the time limit and will be deferred");
                    }
                }
                catch (OperationCanceledException)
                {
                    // This is expected if the batch times out
                    if (log.IsDebugEnabled)
                        log.Debug("API request batch processing was cancelled due to timeout");
                }
                catch (AggregateException ae)
                {
                    foreach (var ex in ae.Flatten().InnerExceptions)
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

                    if (cancellationToken.CanBeCanceled)
                    {
                        // Create a task that will complete when either the handler completes or cancellation is requested
                        var delayTask = Task.Delay(Timeout.Infinite, cancellationToken);
                        var completedTask = await Task.WhenAny(task, delayTask).ConfigureAwait(false);
                        
                        if (completedTask == task)
                        {
                            // Handler completed normally
                            // Make sure to await the task to propagate any exceptions
                            await task.ConfigureAwait(false);
                            _completionSource.TrySetResult(true);
                        }
                        else
                        {
                            // Cancellation was requested
                            throw new OperationCanceledException(cancellationToken);
                        }
                    }
                    else
                    {
                        // No cancellation token, just await the task directly
                        await task.ConfigureAwait(false);
                        _completionSource.TrySetResult(true);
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
            /// <remarks>
            /// This method is kept for backward compatibility but is no longer used directly by ExecuteHandlerWithCancellation.
            /// The logic has been inlined in ExecuteHandlerWithCancellation for better control of task completion.
            /// </remarks>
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