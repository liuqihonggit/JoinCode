namespace AotSafety.Shared;

/// <summary>
/// 死代码根语义共享辅助：分析器（JCC7001/2/3）与 jcc-audit 使用同一套根判定口径。
/// analyzer-safe：只读符号与语法，不做 IO，netstandard2.0 可编译。
/// </summary>
public static class DeadCodeRootSemantics {
    /// <summary>判断方法是否静态入口 Main。</summary>
    /// <param name="method">方法符号。</param>
    /// <returns>是否为入口。</returns>
    public static bool IsEntryPoint(IMethodSymbol? method) =>
        method is not null && method.IsStatic && method.Name == "Main" && method.MethodKind == MethodKind.Ordinary;

    /// <summary>判断是否为静态构造函数。</summary>
    /// <param name="method">方法符号。</param>
    /// <returns>是否为静态构造函数。</returns>
    public static bool IsStaticConstructor(IMethodSymbol? method) =>
        method is not null && method.MethodKind == MethodKind.StaticConstructor;

    /// <summary>判断是否带 ModuleInitializer 特性。</summary>
    /// <param name="method">方法符号。</param>
    /// <returns>是否为模块初始化器。</returns>
    public static bool IsModuleInitializer(IMethodSymbol? method) =>
        method is not null && method.GetAttributes().Any(a =>
            a.AttributeClass?.ToDisplayString() == "System.Runtime.CompilerServices.ModuleInitializerAttribute");

    /// <summary>判断方法是否带非编译器生成特性的用户特性（与 CLI attribute 根同源）。</summary>
    /// <param name="method">方法符号。</param>
    /// <returns>是否带用户特性。</returns>
    public static bool HasUserAttributes(IMethodSymbol? method) =>
        method is not null && method.GetAttributes().Any(a => !IsCompilerGeneratedAttribute(a));

    /// <summary>判断特性是否属于编译器生成类别（System.Runtime.CompilerServices）。</summary>
    /// <param name="attribute">特性数据。</param>
    /// <returns>是否为编译器生成特性。</returns>
    public static bool IsCompilerGeneratedAttribute(AttributeData attribute) {
        var ns = attribute.AttributeClass?.ContainingNamespace?.ToDisplayString() ?? string.Empty;
        return ns.StartsWith("System.Runtime.CompilerServices", StringComparison.Ordinal);
    }

    /// <summary>判断方法是否为源码生成器入口（Initialize/Execute 实现 Roslyn 生成器接口）。</summary>
    /// <param name="method">方法符号。</param>
    /// <returns>是否为生成器入口。</returns>
    public static bool IsGeneratorEntry(IMethodSymbol? method) {
        if (method is null || method.IsStatic || method.DeclaredAccessibility != Accessibility.Public) return false;
        if (method.Name != "Initialize" && method.Name != "Execute") return false;
        foreach (var iface in method.ContainingType.AllInterfaces) {
            var name = iface.ToDisplayString();
            if (name == "Microsoft.CodeAnalysis.IIncrementalGenerator" || name == "Microsoft.CodeAnalysis.ISourceGenerator")
                return true;
        }
        return false;
    }

    /// <summary>判断方法是否外部可见（public/protected 且外层类型均外部可见）。</summary>
    /// <param name="method">方法符号。</param>
    /// <returns>是否外部可见。</returns>
    public static bool IsExternallyVisible(IMethodSymbol? method) {
        if (method is null) return false;
        if (method.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal))
            return false;
        return IsExternallyVisibleType(method.ContainingType);
    }

    /// <summary>判断类型是否外部可见（含外层类型链）。</summary>
    /// <param name="type">类型符号。</param>
    /// <returns>是否外部可见。</returns>
    public static bool IsExternallyVisibleType(INamedTypeSymbol? type) {
        if (type is null) return false;
        for (var current = type; current is not null; current = current.ContainingType) {
            if (current.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal))
                return false;
        }
        return true;
    }

    /// <summary>判断方法是否实现接口成员（含显式实现）；接口实现保留为保护根。</summary>
    /// <param name="method">方法符号。</param>
    /// <returns>是否为接口实现。</returns>
    public static bool IsInterfaceImplementation(IMethodSymbol? method) {
        if (method is null) return false;
        if (method.ExplicitInterfaceImplementations.Length > 0) return true;
        var containingType = method.ContainingType;
        if (containingType is null) return false;
        foreach (var iface in containingType.AllInterfaces) {
            foreach (var ifaceMember in iface.GetMembers(method.Name)) {
                if (ifaceMember is not IMethodSymbol ifaceMethod || method.Parameters.Length != ifaceMethod.Parameters.Length) continue;
                if (ParametersMatch(method, ifaceMethod)) return true;
            }
        }
        return false;
    }

    /// <summary>判断方法是否为重写方法；重写方法保留为保护根。</summary>
    /// <param name="method">方法符号。</param>
    /// <returns>是否为重写。</returns>
    public static bool IsOverride(IMethodSymbol? method) =>
        method is not null && (method.IsOverride || method.OverriddenMethod is not null);

    /// <summary>判断方法是否自动保护根（入口/静态构造/模块初始化/用户特性/生成器入口/契约外部可见/接口实现/重写）。</summary>
    /// <param name="method">方法符号。</param>
    /// <returns>是否为保护根。</returns>
    public static bool IsProtectionRoot(IMethodSymbol? method) {
        if (method is null) return false;
        return IsEntryPoint(method)
            || IsStaticConstructor(method)
            || IsModuleInitializer(method)
            || HasUserAttributes(method)
            || IsGeneratorEntry(method)
            || IsExternallyVisible(method)
            || IsInterfaceImplementation(method)
            || IsOverride(method);
    }

    private static bool ParametersMatch(IMethodSymbol method, IMethodSymbol ifaceMethod) {
        for (var i = 0; i < method.Parameters.Length; i++) {
            if (!method.Parameters[i].Type.Equals(ifaceMethod.Parameters[i].Type, SymbolEqualityComparer.Default))
                return false;
        }
        return true;
    }
}