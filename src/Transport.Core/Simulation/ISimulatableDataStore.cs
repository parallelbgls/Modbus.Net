namespace Transport.Simulation
{
    /// <summary>
    ///     Interface for data stores that support PLC simulation.
    ///     Implementations can execute simulated scan cycles to update internal state.
    /// </summary>
    public interface ISimulatableDataStore
    {
        /// <summary>
        ///     Executes a single PLC scan cycle for simulation purposes.
        ///     This method is called periodically to simulate PLC logic execution.
        /// </summary>
        /// <remarks>
        ///     Implementations should update internal state based on simulated logic.
        ///     Default implementation does nothing.
        /// </remarks>
        void SimulateScanCycle()
        {
        }

        /// <summary>
        ///     Gets the current scan cycle count.
        /// </summary>
        /// <returns>The number of scan cycles executed.</returns>
        /// <remarks>
        ///     Default implementation returns 0.
        /// </remarks>
        int GetScanCycleCount()
        {
            return 0;
        }
    }
}
