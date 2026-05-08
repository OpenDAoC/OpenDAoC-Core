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

        /// <summary>
        /// Constructor for API route attribute
        /// </summary>
        /// <param name="method">HTTP method (GET, POST, PUT, DELETE, PATCH)</param>
        /// <param name="route">Route path (e.g., "/login")</param>
        /// <param name="description">Description of the route</param>
        /// <param name="requiresAuth">Whether the route requires authentication</param>
        public APIRouteAttribute(APIMethod method, string route, string description = "")
        {
            m_method = method;
            m_route = route;
            m_description = description;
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

    }
}
