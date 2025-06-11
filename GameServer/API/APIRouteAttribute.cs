using System;

namespace DOL.GS.API
{
    /// <summary>
    /// Marks a class as an API route handler
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
    public class APIRouteAttribute : Attribute
    {
        private APIMethod m_method;
        private string m_route;
        private string m_description;
        private bool m_requiresAuth;
        private bool m_runOnGameLoop;

        /// <summary>
        /// Constructor for API route attribute
        /// </summary>
        /// <param name="method">HTTP method (GET, POST, PUT, DELETE, PATCH)</param>
        /// <param name="route">Route path (e.g., "/login")</param>
        /// <param name="description">Description of the route</param>
        /// <param name="requiresAuth">Whether the route requires authentication</param>
        /// <param name="runOnGameLoop">Whether the route handler should run on the gameloop (default: false)</param>
        public APIRouteAttribute(APIMethod method, string route, string description = "", bool runOnGameLoop = false)
        {
            m_method = method;
            m_route = route;
            m_description = description;
            m_runOnGameLoop = runOnGameLoop;
        }

        /// <summary>
        /// Gets the HTTP method for this route
        /// </summary>
        public APIMethod Method
        {
            get { return m_method; }
        }

        /// <summary>
        /// Gets the route path
        /// </summary>
        public string Route
        {
            get { return m_route; }
        }

        /// <summary>
        /// Gets the description of the route
        /// </summary>
        public string Description
        {
            get { return m_description; }
        }

        /// <summary>
        /// Gets whether the route requires authentication
        /// </summary>
        public bool RequiresAuth
        {
            get { return m_requiresAuth; }
        }

        /// <summary>
        /// Gets whether the route handler should run on the gameloop
        /// </summary>
        public bool RunOnGameLoop
        {
            get { return m_runOnGameLoop; }
        }
    }
}
