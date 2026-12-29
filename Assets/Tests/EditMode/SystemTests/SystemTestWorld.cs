using System;
using System.Collections.Generic;
using Unity.Core;
using Unity.Entities;
using Unity.Scripting.LifecycleManagement;

namespace TanksKombat2.Tests.EditMode.SystemTests
{
    // EditMode fixture for system tests: a plain World that holds exactly the given systems and is
    // ticked by hand with a fixed time step, so every update is one deterministic simulation step.
    // A command buffer recorded during an update is played back at the start of the next one.
    [NoAutoStaticsCleanup]
    internal class SystemTestWorld : IDisposable
    {
        private static readonly HashSet<Type> RootGroups = new HashSet<Type>
        {
            typeof(InitializationSystemGroup), typeof(SimulationSystemGroup), typeof(PresentationSystemGroup)
        };

        public const float FixedStep = 1f / 60f;

        private readonly HashSet<Type> _groups = new HashSet<Type>();
        private double _elapsedTime;

        public SystemTestWorld(params Type[] systems)
            : this(WorldFlags.Simulation, systems)
        {
        }

        public SystemTestWorld(WorldFlags flags, params Type[] systems)
        {
            World = new World(GetType().Name, flags);

            foreach (var system in systems)
                CreateGroupsOf(system);

            // Systems land in the groups their [UpdateInGroup] attributes name.
            DefaultWorldInitialization.AddSystemsToRootLevelSystemGroups(World, systems);
        }

        public World World { get; }

        public EntityManager EntityManager => World.EntityManager;

        public void Tick(int count = 1)
        {
            for (var i = 0; i < count; i++)
            {
                World.SetTime(new TimeData(_elapsedTime, FixedStep));
                _elapsedTime += FixedStep;
                World.Update();
            }
        }

        public void Dispose()
        {
            World.Dispose();

            // The levels the test handed to the world live in blobs of their own.
            TestLevelBuilder.DisposeAll();
        }

        public Entity CreateSingleton<T>(T value) where T : unmanaged, IComponentData
        {
            return EntityManager.CreateSingleton(value);
        }

        public T GetSingleton<T>() where T : unmanaged, IComponentData
        {
            return EntityManager.GetComponentData<T>(SingletonEntity<T>());
        }

        public void SetSingleton<T>(T value) where T : unmanaged, IComponentData
        {
            EntityManager.SetComponentData(SingletonEntity<T>(), value);
        }

        // Write access to the singleton, for changing single fields in place.
        public RefRW<T> AccessSingleton<T>() where T : unmanaged, IComponentData
        {
            return EntityManager.GetComponentDataRW<T>(SingletonEntity<T>());
        }

        public DynamicBuffer<T> GetSingletonBuffer<T>(bool isReadOnly = true) where T : unmanaged, IBufferElementData
        {
            return EntityManager.GetBuffer<T>(SingletonEntity<T>(), isReadOnly);
        }

        // The only entity carrying T; fails the test when there is none or more than one.
        public Entity SingletonEntity<T>() where T : unmanaged
        {
            using var query = EntityManager.CreateEntityQuery(typeof(T));
            return query.GetSingletonEntity();
        }

        public int Count<T>() where T : unmanaged
        {
            return Count(typeof(T));
        }

        public int Count(params ComponentType[] types)
        {
            using var query = EntityManager.CreateEntityQuery(types);
            return query.CalculateEntityCount();
        }

        // AddSystemsToRootLevelSystemGroups only adds a system to a group that already exists; a missing
        // group is reported with a warning and the system silently never updates. So the groups named by
        // the systems' [UpdateInGroup] attributes are created first and attached to their own parents.
        private void CreateGroupsOf(Type systemType)
        {
            foreach (UpdateInGroupAttribute attribute in systemType.GetCustomAttributes(typeof(UpdateInGroupAttribute), false))
                CreateGroup(attribute.GroupType);
        }

        private void CreateGroup(Type groupType)
        {
            if (RootGroups.Contains(groupType) || !_groups.Add(groupType))
                return;

            var group = World.GetOrCreateSystemManaged(groupType);
            foreach (UpdateInGroupAttribute attribute in groupType.GetCustomAttributes(typeof(UpdateInGroupAttribute), false))
            {
                // The root groups are created by AddSystemsToRootLevelSystemGroups, after this.
                var parent = (ComponentSystemGroup)World.GetOrCreateSystemManaged(attribute.GroupType);
                parent.AddSystemToUpdateList(group);
            }
        }
    }
}
