namespace JoinCode.Abstractions.Attributes;

/// <summary>
/// 服务生命周期 — 与 Microsoft.Extensions.DependencyInjection.ServiceLifetime 对齐
/// <para>ADR 0180：服务装配声明在 <c>resources/composition/services/*.yaml</c>（<c>lifetime:</c>），
/// 本枚举只作为生成代码与零件描述符的载体，不再有类上的 <c>清单声明</c> 特性。</para>
/// </summary>
public enum ServiceLifetime {
    [EnumValue("singleton")]
    Singleton = 0,
    [EnumValue("scoped")]
    Scoped = 1,
    [EnumValue("transient")]
    Transient = 2,
}
