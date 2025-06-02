using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Builder;
using log4net;

namespace DOL.GS.API
{
    /// <summary>
    /// Manager for API routes discovery and registration
    /// </summary>
    public static class APIRouteMgr
    {
        private static readonly Logging.Logger log = Logging.LoggerManager.Create(MethodBase.GetCurrentMethod().DeclaringType);
        
        // Dictionary to store registered routes
        private static readonly Dictionary<string, RouteInfo> m_apiRoutes = new Dictionary<string, RouteInfo>();

        /// <summary>
        /// Represents information about a registered API route
        /// </summary>
        private class RouteInfo
        {
            public APIMethod Method { get; set; }
            public string Route { get; set; }
            public string Description { get; set; }
            public bool RequiresAuth { get; set; }
            public bool RunOnGameLoop { get; set; }
            public IAPIRouteHandler Handler { get; set; }
            
            public override string ToString()
            {
                return $"{Method} {Route} (Auth: {RequiresAuth}, GameLoop: {RunOnGameLoop})";
            }
        }

        /// <summary>
        /// Discovers and loads all API routes from assemblies
        /// </summary>
        /// <returns>True if successful</returns>
        public static bool LoadAPIRoutes()
        {
            m_apiRoutes.Clear();
            
            foreach (var assembly in ScriptMgr.GameServerScripts)
            {
                if (log.IsDebugEnabled)
                    log.Debug($"APIRouteMgr: Searching for API routes in {assembly.GetName()}");
                
                // Walk through each type in the assembly
                foreach (Type type in assembly.GetTypes())
                {
                    // Pick up a class that implements IAPIRouteHandler
                    if (!type.IsClass) continue;
                    if (type.GetInterface(nameof(IAPIRouteHandler)) == null) continue;

                    try
                    {
                        object[] attributes = type.GetCustomAttributes(typeof(APIRouteAttribute), false);
                        foreach (APIRouteAttribute attribute in attributes)
                        {
                            string routeKey = $"{attribute.Method}:{attribute.Route}";
                            
                            if (m_apiRoutes.ContainsKey(routeKey))
                            {
                                if (log.IsWarnEnabled)
                                    log.Warn($"APIRouteMgr: Route '{routeKey}' is already registered. Skipping duplicate registration from {type.FullName}");
                                continue;
                            }
                            
                            if (log.IsDebugEnabled)
                                log.Debug($"APIRouteMgr: Registering route - {attribute.Method} '{attribute.Route}' - ({attribute.Description}) Auth required: {attribute.RequiresAuth}, Run on GameLoop: {attribute.RunOnGameLoop}");

                            var routeInfo = new RouteInfo
                            {
                                Method = attribute.Method,
                                Route = attribute.Route,
                                Description = attribute.Description,
                                RequiresAuth = attribute.RequiresAuth,
                                RunOnGameLoop = attribute.RunOnGameLoop,
                                Handler = (IAPIRouteHandler)Activator.CreateInstance(type)
                            };
                            
                            m_apiRoutes.Add(routeKey, routeInfo);
                        }
                    }
                    catch (Exception e)
                    {
                        if (log.IsErrorEnabled)
                            log.Error("Error loading API route", e);
                    }
                }
            }

            if (log.IsInfoEnabled)
                log.Info($"Loaded {m_apiRoutes.Count} API routes");

            return true;
        }

        /// <summary>
        /// Registers all discovered API routes with the web application
        /// </summary>
        /// <param name="app">The web application to register routes with</param>
        public static void RegisterRoutes(WebApplication app)
        {
            foreach (var routeInfo in m_apiRoutes.Values)
            {
                RegisterRoute(app, routeInfo);
            }
        }

        /// <summary>
        /// Registers a single route with the web application
        /// </summary>
        /// <param name="app">The web application to register the route with</param>
        /// <param name="routeInfo">Information about the route to register</param>
        private static void RegisterRoute(WebApplication app, RouteInfo routeInfo)
        {
            Func<HttpContext, Task> handlerFunc = async (context) =>
            {
                // Check authentication if required
                if (routeInfo.RequiresAuth)
                {
                    // TODO: Implement authentication check
                    // For now, just using a placeholder
                    bool isAuthenticated = context.User?.Identity?.IsAuthenticated ?? false;
                    if (!isAuthenticated)
                    {
                        context.Response.StatusCode = 401; // Unauthorized
                        await context.Response.WriteAsJsonAsync(new { error = "Authentication required" });
                        return;
                    }
                }

                try
                {
                    if (routeInfo.RunOnGameLoop)
                    {
                        // Handle the request through the API service to ensure it runs in the game loop
                        await ApiService.EnqueueRequest(context, async (ctx) =>
                        {
                            await routeInfo.Handler.HandleRequest(ctx);
                        });
                    }
                    else
                    {
                        // Handle the request directly without going through the game loop
                        await routeInfo.Handler.HandleRequest(context);
                    }
                }
                catch (Exception ex)
                {
                    log.Error($"Error handling API request to {routeInfo.Method} {routeInfo.Route}", ex);
                    context.Response.StatusCode = 500;
                    await context.Response.WriteAsJsonAsync(new { error = "Internal server error" });
                }
            };

            // Register the route with the appropriate HTTP method
            switch (routeInfo.Method)
            {
                case APIMethod.GET:
                    app.MapGet(routeInfo.Route, handlerFunc);
                    break;
                case APIMethod.POST:
                    app.MapPost(routeInfo.Route, handlerFunc);
                    break;
                case APIMethod.PUT:
                    app.MapPut(routeInfo.Route, handlerFunc);
                    break;
                case APIMethod.DELETE:
                    app.MapDelete(routeInfo.Route, handlerFunc);
                    break;
                case APIMethod.PATCH:
                    app.MapMethods(routeInfo.Route, new[] { "PATCH" }, handlerFunc);
                    break;
                default:
                    log.Error($"Unsupported HTTP method: {routeInfo.Method}");
                    break;
            }

            if (log.IsDebugEnabled)
                log.Debug($"Registered API route: {routeInfo}");
        }

        /// <summary>
        /// Gets all registered API routes
        /// </summary>
        /// <returns>A list of registered routes</returns>
        public static IEnumerable<string> GetRegisteredRoutes()
        {
            var routes = new List<string>();
            
            foreach (var routeInfo in m_apiRoutes.Values)
            {
                routes.Add($"{routeInfo.Method} {routeInfo.Route} - {routeInfo.Description}");
            }
            
            return routes;
        }
    }
}
