using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;

namespace FramePipelineCheck
{
    // Fixed scene providers use typed fields rather than DispatchProxy, whose
    // getter argument arrays allocate on the shipped .NET 6 runtime.
    internal static class DirectFixtureStub
    {
        internal static T Create<T>(Dictionary<string, object> Values) where T : class
        {
            var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("SceneFixture" + Guid.NewGuid().ToString("N")), AssemblyBuilderAccess.Run);
            var type = assembly.DefineDynamicModule("Fixture").DefineType("Fixed" + typeof(T).Name, TypeAttributes.Public | TypeAttributes.Sealed);
            type.DefineDefaultConstructor(MethodAttributes.Public);
            var fields = new Dictionary<string, object>();
            var next = 0;
            foreach (var contract in typeof(T).GetInterfaces().Append(typeof(T)))
            {
                type.AddInterfaceImplementation(contract);
                foreach (var member in contract.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    var implementation = type.DefineMethod("Member" + next++, MethodAttributes.Private | MethodAttributes.Virtual |
                        MethodAttributes.Final | MethodAttributes.NewSlot | MethodAttributes.HideBySig);
                    var generic = new Dictionary<Type, Type>();
                    var parameters = member.GetGenericArguments();
                    if (parameters.Length > 0)
                    {
                        var builders = implementation.DefineGenericParameters(parameters.Select(p => p.Name).ToArray());
                        for (var i = 0; i < parameters.Length; i++) generic.Add(parameters[i], builders[i]);
                        for (var i = 0; i < parameters.Length; i++)
                        {
                            builders[i].SetGenericParameterAttributes(parameters[i].GenericParameterAttributes);
                            var constraints = parameters[i].GetGenericParameterConstraints();
                            var parent = constraints.FirstOrDefault(c => !c.IsInterface);
                            if (parent != null) builders[i].SetBaseTypeConstraint(Map(parent));
                            builders[i].SetInterfaceConstraints(constraints.Where(c => c.IsInterface).Select(Map).ToArray());
                        }
                    }
                    Type Map(Type Value)
                    {
                        if (generic.TryGetValue(Value, out var mapped)) return mapped;
                        if (Value.IsByRef) return Map(Value.GetElementType()).MakeByRefType();
                        if (Value.IsPointer) return Map(Value.GetElementType()).MakePointerType();
                        if (Value.IsArray) return Value.GetArrayRank() == 1 ? Map(Value.GetElementType()).MakeArrayType() : Map(Value.GetElementType()).MakeArrayType(Value.GetArrayRank());
                        if (Value.IsGenericType && Value.ContainsGenericParameters)
                            return Value.GetGenericTypeDefinition().MakeGenericType(Value.GetGenericArguments().Select(Map).ToArray());
                        return Value;
                    }
                    implementation.SetReturnType(Map(member.ReturnType));
                    implementation.SetParameters(member.GetParameters().Select(p => Map(p.ParameterType)).ToArray());
                    var il = implementation.GetILGenerator();
                    if (Values.TryGetValue(member.Name, out var value))
                    {
                        if (member.ReturnType != typeof(void))
                        {
                            var field = type.DefineField("Value" + next, member.ReturnType, FieldAttributes.Public);
                            fields.Add(field.Name, value);
                            il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldfld, field);
                        }
                        il.Emit(OpCodes.Ret);
                    }
                    else
                    {
                        il.Emit(OpCodes.Ldstr, "Unexpected game call: " + member.Name);
                        il.Emit(OpCodes.Newobj, typeof(InvalidOperationException).GetConstructor(new[] { typeof(string) }));
                        il.Emit(OpCodes.Throw);
                    }
                    type.DefineMethodOverride(implementation, member);
                }
            }
            var concrete = type.CreateType();
            var result = (T)Activator.CreateInstance(concrete);
            foreach (var field in fields) concrete.GetField(field.Key).SetValue(result, field.Value);
            return result;
        }
    }
}
