using System.Reflection;
using System.Reflection.Emit;
using ByteShelf.Plugins;
using ByteShelfCommon;
using Microsoft.AspNetCore.Mvc;

namespace ByteShelf.Server.Tests.TestUtilities
{
    /// <summary>A plugin's server assembly written by a test, for what a compiled one cannot be without failing to build or always failing to load.</summary>
    public sealed class EmittedPlugin
    {
        private readonly ModuleBuilder _module;

        private EmittedPlugin(ModuleBuilder module)
        {
            _module = module;
        }

        public static void Write(string path, Action<EmittedPlugin> add)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            PersistedAssemblyBuilder assembly = new PersistedAssemblyBuilder(new AssemblyName(name) { Version = new System.Version(1, 0, 0, 0) }, typeof(object).Assembly);
            add(new EmittedPlugin(assembly.DefineDynamicModule(name)));
            assembly.Save(path);
        }

        /// <summary>An entry class that registers nothing.</summary>
        public void AddEntry(string name)
        {
            DefineEntry(name).CreateType();
        }

        /// <summary>An entry class that registers nothing, compiled against <paramref name="version"/> of the contract.</summary>
        public void AddEntryAgainst(System.Version version)
        {
            PersistedAssemblyBuilder contract = new PersistedAssemblyBuilder(new AssemblyName(typeof(IByteShelfPlugin).Assembly.GetName().Name!) { Version = version }, typeof(object).Assembly);
            ModuleBuilder module = contract.DefineDynamicModule("Contract");
            TypeBuilder builder = module.DefineType(typeof(IPluginBuilder).FullName!, TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
            TypeBuilder plugin = module.DefineType(typeof(IByteShelfPlugin).FullName!, TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
            plugin.DefineMethod(nameof(IByteShelfPlugin.Configure), MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.Abstract, typeof(void), [builder]);
            builder.CreateType();
            plugin.CreateType();

            DefineEntry("Entry", plugin, builder).CreateType();
        }

        public void AddThrowingEntry(string message)
        {
            TypeBuilder type = DefineEntry("Throwing");
            ILGenerator body = type.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, Type.EmptyTypes).GetILGenerator();
            body.Emit(OpCodes.Ldstr, message);
            body.Emit(OpCodes.Newobj, typeof(InvalidOperationException).GetConstructor([typeof(string)])!);
            body.Emit(OpCodes.Throw);
            type.CreateType();
        }

        /// <summary>A method, which nothing calls, that uses <paramref name="version"/> of <c>ByteShelfCommon</c>.</summary>
        public void AddUseOfCommon(System.Version version)
        {
            AddUseOf(typeof(ShelfPath).Assembly.GetName().Name!, version);
        }

        /// <summary>A method, which nothing calls, that uses <paramref name="version"/> of the assembly <paramref name="name"/>.</summary>
        public void AddUseOf(string name, System.Version version)
        {
            PersistedAssemblyBuilder used = new PersistedAssemblyBuilder(new AssemblyName(name) { Version = version }, typeof(object).Assembly);
            TypeBuilder added = used.DefineDynamicModule(name).DefineType("Added", TypeAttributes.Public);
            added.CreateType();

            TypeBuilder type = _module.DefineType($"Using{name}", TypeAttributes.NotPublic);
            ILGenerator body = type.DefineMethod("Use", MethodAttributes.Public, typeof(void), Type.EmptyTypes).GetILGenerator();
            body.Emit(OpCodes.Ldtoken, added);
            body.Emit(OpCodes.Pop);
            body.Emit(OpCodes.Ret);
            type.CreateType();
        }

        /// <summary>A controller with one action, on the route <paramref name="template"/>.</summary>
        public void AddController(string name, string template)
        {
            TypeBuilder type = _module.DefineType(name, TypeAttributes.Public, typeof(ControllerBase));
            MethodBuilder action = type.DefineMethod("Get", MethodAttributes.Public, typeof(void), Type.EmptyTypes);
            action.GetILGenerator().Emit(OpCodes.Ret);
            action.SetCustomAttribute(new CustomAttributeBuilder(typeof(HttpGetAttribute).GetConstructor([typeof(string)])!, [template]));

            type.CreateType();
        }

        private TypeBuilder DefineEntry(string name)
        {
            return DefineEntry(name, typeof(IByteShelfPlugin), typeof(IPluginBuilder));
        }

        private TypeBuilder DefineEntry(string name, Type plugin, Type builder)
        {
            TypeBuilder type = _module.DefineType(name, TypeAttributes.Public | TypeAttributes.Class, typeof(object), [plugin]);
            MethodBuilder method = type.DefineMethod(nameof(IByteShelfPlugin.Configure), MethodAttributes.Public | MethodAttributes.Virtual, typeof(void), [builder]);
            method.GetILGenerator().Emit(OpCodes.Ret);
            return type;
        }
    }
}
