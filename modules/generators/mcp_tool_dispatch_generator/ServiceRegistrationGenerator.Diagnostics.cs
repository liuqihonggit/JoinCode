namespace McpToolDispatch.Generator;

public sealed partial class ServiceRegistrationGenerator {
    private static readonly DiagnosticDescriptor DiCycleRule = new(
        "JCC4011",
        "DI 循环依赖",
        "检测到 DI 循环依赖: {0}。请用延迟解析打破循环，或用 [AllowCycle(\"原因\")] 标记已知合法循环。",
        "DIServiceRegistration",
        DiagnosticSeverity.Error,
        true,
        "DI 循环依赖会导致运行期容器解析时栈溢出或死锁. 编译期检测可在开发阶段立即发现问题.");

    private static readonly DiagnosticDescriptor DiDuplicateRegisterRule = new(
        "JCC4012",
        "DI 重复注册",
        "类 '{0}' 对服务类型 '{1}' 重复注册。同一服务类型在同一实现上只能出现一次，重复条目会导致 DI 容器行为不确定。请删除服务清单里的多余条目。",
        "DIServiceRegistration",
        DiagnosticSeverity.Error,
        true,
        "同一服务类型在同一实现上重复注册会导致 DI 容器注册冲突. 编译期检测可在开发阶段立即发现问题. 对齐 ADR 0180（YAML 服务装配单一真相）.");

    private static readonly DiagnosticDescriptor ManifestAmbiguousInterfaceRule = new(
        "JCC4030",
        "服务清单条目的接口歧义",
        "清单条目 '{0}'（{1}）在实现类型 '{2}' 上匹配到多个同名接口。接口必须唯一可判定，禁止猜测。",
        "DIServiceRegistration",
        DiagnosticSeverity.Error,
        true,
        "同名接口来自不同命名空间时, 选错接口会让服务解析不到想注入的类型; 应改用更明确的 ID 或拆分接口.");

    private static readonly DiagnosticDescriptor ManifestInterfaceNotFoundRule = new(
        "JCC4031",
        "服务清单条目匹配不到服务类型",
        "清单条目 '{0}'（{1}）在实现类型 '{2}' 的接口与基类里找不到同名类型。id 必须与接口/基类短名（或实现短名）一致；" +
        "无法用短名判定时请用 service: 显式写服务类型全名。",
        "DIServiceRegistration",
        DiagnosticSeverity.Error,
        true,
        "清单是装配的唯一真相, 写错的 id 会让服务静默不注册; 编译期当场指出比运行期缺服务好查.");

    private static readonly DiagnosticDescriptor ManifestMemberNotFoundRule = new(
        "JCC4033",
        "服务清单表达式条目的成员不存在",
        "清单条目 '{0}'（{1}）的 '{2}' 在类型 '{3}' 上找不到静态成员。factory 必须是静态方法，instance 必须是静态字段/属性。",
        "DIServiceRegistration",
        DiagnosticSeverity.Error,
        true,
        "YAML 是装配的唯一真相, 成员名写错会让服务静默不注册; 编译期当场指出比运行期缺服务好查.");

    private static readonly DiagnosticDescriptor ManifestFactorySignatureRule = new(
        "JCC4034",
        "服务清单工厂零件签名不合法",
        "清单条目 '{0}'（{1}）的工厂方法 '{2}' 签名不合法：必须静态、非 void，参数可由 DI 解析" +
        "（禁止 ref/out/in、指针、ref struct），或为单个 (IServiceProvider)；同名重载无法唯一判定时也报此错。",
        "DIServiceRegistration",
        DiagnosticSeverity.Error,
        true,
        "生成器要直接生成调用表达式并逐个 GetRequiredService, 签名不符会生成无法编译或语义错误的代码 (ADR 0183).");

    private static readonly DiagnosticDescriptor ManifestIdMismatchRule = new(
        "JCC4035",
        "服务清单表达式条目 id 与服务类型不一致",
        "清单条目 '{0}'（{1}）的工厂/实例返回类型短名是 '{2}'，与 id 短名 '{3}' 不一致。请改用与返回类型一致的 id，或用 service: 显式声明服务类型。",
        "DIServiceRegistration",
        DiagnosticSeverity.Error,
        true,
        "partId 必须能与服务类型一一对应, 否则清单可读性与零件开关都会失真 (ADR 0179).");

    private static readonly DiagnosticDescriptor ManifestEnvSwitchIncompleteRule = new(
        "JCC4036",
        "服务清单 envSwitch 声明不完整",
        "清单条目 '{0}'（{1}）的 envSwitch 声明不完整：必须写 envValue 与 whenMatch，" +
        "且不能与 type / factory / instance 并存（ADR 0184）。",
        "DIServiceRegistration",
        DiagnosticSeverity.Error,
        true,
        "envSwitch 是运行期二选一声明, 缺分支会让装配静默退化成不注册; 编译期当场指出.");

    private static readonly DiagnosticDescriptor ManifestEnvSwitchInvalidRule = new(
        "JCC4037",
        "服务清单 envSwitch 键或分支类型不合法",
        "清单条目 '{0}'（{1}）的 envSwitch='{2}' {3}。",
        "DIServiceRegistration",
        DiagnosticSeverity.Error,
        true,
        "环境变量枚举成员或分支返回类型写错, 会让切换语义与声明不一致; 编译期拦下 (ADR 0184).");

    private static readonly DiagnosticDescriptor ManifestServiceNotFoundRule = new(
        "JCC4032",
        "服务清单条目的 service 无法解析",
        "清单条目 '{0}'（{1}）的 service='{2}' 无法解析为类型。必须是完整命名空间的全限定名。",
        "DIServiceRegistration",
        DiagnosticSeverity.Error,
        true,
        "显式写死的服务类型拼错会让注册静默丢失, 编译期必须拦下.");
}
