    using System;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace DOL.GS.API.RateLimiting
{
    /// <summary>
    /// Extension methods for adding rate limiting to the application
    /// </summary>
    public static class RateLimitingExtensions
    {
        /// <summary>
        /// Add rate limiting services to the dependency injection container
        /// </summary>
        public static IServiceCollection AddRateLimiting(this IServiceCollection services, Action<RateLimitOptions> configureOptions = null)
        {
            // Create default options
            var options = new RateLimitOptions();
            
            // Apply custom configuration if provided
            configureOptions?.Invoke(options);
            
            // Register options
            services.AddSingleton(options);
            
            // Register rate limit store
            services.AddSingleton<IRateLimitStore, MemoryRateLimitStore>();
            
            return services;
        }

        /// <summary>
        /// Add rate limiting middleware to the request pipeline
        /// </summary>
        public static IApplicationBuilder UseRateLimiting(this IApplicationBuilder app)
        {
            return app.UseMiddleware<RateLimitingMiddleware>();
        }
    }
}
