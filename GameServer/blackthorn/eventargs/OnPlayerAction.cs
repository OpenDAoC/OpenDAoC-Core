using DOL.GS;
using System;

[AttributeUsage(AttributeTargets.Method, Inherited = false, AllowMultiple = false)]
public class OnPlayerActionAttribute : Attribute
{
    public EPlayerAction Action { get; }

    public OnPlayerActionAttribute(EPlayerAction action)
    {
        Action = action;
    }
}