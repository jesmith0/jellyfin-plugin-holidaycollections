using System;
using System.Reflection;

namespace Jellyfin.Plugin.HolidayCollections.Tests;

/// <summary>Stands in for one of Jellyfin's large interfaces: every call goes to one function.</summary>
public class Fake : DispatchProxy
{
    private Func<MethodInfo, object?[], object?> _handle = (_, _) => null;

    public static T Of<T>(Func<MethodInfo, object?[], object?> handle)
        where T : class
    {
        var fake = Create<T, Fake>();
        ((Fake)(object)fake)._handle = handle;
        return fake;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => _handle(targetMethod!, args ?? []);
}
