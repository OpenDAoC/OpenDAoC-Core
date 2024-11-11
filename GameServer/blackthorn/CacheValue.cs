using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DOL.GS
{
    public class CacheValue<T>
    {
        private T m_value; 
        public long m_cacheExpiresTime;

        public void Set(T t, long secondsToCache)
        {
            m_value = t;
            m_cacheExpiresTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + secondsToCache;
        }
        public T GetOrUpdate(Func<T> func, long secondsToCache)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (now <= m_cacheExpiresTime && m_value != null)
            {
                //Console.WriteLine("Returning cached value");
                return m_value;
            }
            T response = func();
            Set(response, secondsToCache);
            //Console.WriteLine("Setting into cache");
            return response;
        }
    }
}
