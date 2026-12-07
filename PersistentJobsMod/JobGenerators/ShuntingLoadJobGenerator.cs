using DV.Logic.Job;
using DV.ThingTypes;
using DV.ThingTypes.TransitionHelpers;
using PersistentJobsMod.Utilities;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace PersistentJobsMod.JobGenerators {
    static class ShuntingLoadJobGenerator {
        public static JobChainController TryGenerateJobChainController(
                StationController startingStation,
                List<CarsPerTrack> carsPerStartingTrack,
                WarehouseMachine sourceWarehouseMachine,
                StationController destinationStation,
                List<TrainCar> trainCars,
                List<CargoType> transportedCargoPerCar,
                System.Random random,
                bool forceCorrectCargoStateOnCars = false)
        {
            var transportedCarLiveries = trainCars.Select(tc => tc.carLivery).ToArray();

            bool ret = false;
            for (int i = 0; i < transportedCarLiveries.Count(); i++)
            {
                TrainCarLivery tcl = transportedCarLiveries[i];
                CargoType ct = transportedCargoPerCar[i];

                if (!ct.ToV2().IsLoadableOnCarType(tcl.parentType))
                {
                    Debug.LogWarning($"[PersistentJobsMod] load: Could not create ChainJob[{JobType.ShuntingLoad}]: {startingStation.logicStation.ID} - {destinationStation.logicStation.ID}. Car {trainCars[i].ID} cannot carry {ct} cargo!");
                    ret = true;
                }
            }

            if (ret) return null;

            var destinationTrack = sourceWarehouseMachine.WarehouseTrack;

            if (!Main.Settings.ShuntingLoadEndsOnLTracks)
            {
                var yto = YardTracksOrganizer.Instance;
                var approxTrainLength = CarSpawner.Instance.GetTotalTrainCarsLength(trainCars.Select(tc => tc.logicCar).ToList(), true);
                destinationTrack = TrackUtilities.GetRandomHavingSpaceOrLongEnoughTrackOrNull(yto, startingStation.logicStation.yard.TransferOutTracks, approxTrainLength, random);

                if (destinationTrack == null)
                {
                    Debug.LogWarning($"[PersistentJobsMod] transport: Could not create ChainJob[{JobType.ShuntingLoad}]: {startingStation.logicStation.ID}. Could not find any TransferOutTrack in {startingStation.logicStation.ID} that is long enough!");
                    return null;
                }
                if ((destinationTrack.ID.yardId != startingStation.stationInfo.YardID))
                {
                    Main._modEntry.Logger.Error($"Mismatch between track and station, this should not happen!");
                    return null;
                }
            }

            Main._modEntry.Logger.Log($"load: attempting to generate {JobType.ShuntingLoad} job from {startingStation.logicStation.ID} to {destinationStation.logicStation.ID} for {trainCars.Count} cars");

            float bonusTimeLimit;
            float initialWage;
            PaymentAndBonusTimeUtilities.CalculateShuntingBonusTimeLimitAndWage(
                JobType.ShuntingLoad,
                carsPerStartingTrack.Count,
                trainCars.Select(tc => tc.carLivery).ToList(),
                transportedCargoPerCar,
                out bonusTimeLimit,
                out initialWage
            );
            var requiredLicenses = JobLicenseType_v2.ListToFlags(LicenseManager.Instance.GetRequiredLicensesForJobType(JobType.ShuntingLoad))
                | JobLicenseType_v2.ListToFlags(LicenseManager.Instance.GetRequiredLicensesForCargoTypes(transportedCargoPerCar))
                | (LicenseManager.Instance.GetRequiredLicenseForNumberOfTransportedCars(trainCars.Count)?.v1 ?? JobLicenses.Basic);
            return GenerateShuntingLoadChainController(
                startingStation,
                carsPerStartingTrack,
                sourceWarehouseMachine,
                destinationStation,
                destinationTrack,
                trainCars,
                transportedCargoPerCar,
                Enumerable.Repeat(1.0f, trainCars.Count).ToList(),
                forceCorrectCargoStateOnCars,
                bonusTimeLimit,
                initialWage,
                requiredLicenses
            );
        }

        private static JobChainController GenerateShuntingLoadChainController(
                StationController startingStation,
                List<CarsPerTrack> carsPerStartingTrack,
                WarehouseMachine loadMachine,
                StationController destinationStation,
                Track destTrack,
                List<TrainCar> orderedTrainCars,
                List<CargoType> orderedCargoTypes,
                List<float> orderedCargoAmounts,
                bool forceCorrectCargoStateOnCars,
                float bonusTimeLimit,
                float initialWage,
                JobLicenses requiredLicenses) {
            var gameObject = new GameObject($"ChainJob[{JobType.ShuntingLoad}]: {startingStation.logicStation.ID} - {destinationStation.logicStation.ID}");
            gameObject.transform.SetParent(startingStation.transform);
            var jobChainController
                = new JobChainController(gameObject);
            var chainData = new StationsChainData(
                startingStation.stationInfo.YardID,
                destinationStation.stationInfo.YardID
            );
            jobChainController.carsForJobChain = TrainCar.ExtractLogicCars(orderedTrainCars);
            var cargoTypeToTrainCarAndAmount
                = new Dictionary<CargoType, List<(TrainCar, float)>>();
            for (var i = 0; i < orderedTrainCars.Count; i++) {
                if (!cargoTypeToTrainCarAndAmount.ContainsKey(orderedCargoTypes[i])) {
                    cargoTypeToTrainCarAndAmount[orderedCargoTypes[i]] = new List<(TrainCar, float)>();
                }
                cargoTypeToTrainCarAndAmount[orderedCargoTypes[i]].Add((orderedTrainCars[i], orderedCargoAmounts[i]));
            }
            var loadData = cargoTypeToTrainCarAndAmount.Select(
                kvPair => new CarsPerCargoType(
                    kvPair.Key,
                    kvPair.Value.Select(t => t.Item1.logicCar).ToList(),
                    kvPair.Value.Aggregate(0.0f, (sum, t) => sum + t.Item2)
                )).ToList();
            var staticShuntingLoadJobDefinition
                = gameObject.AddComponent<StaticShuntingLoadJobDefinition>();
            staticShuntingLoadJobDefinition.PopulateBaseJobDefinition(
                startingStation.logicStation,
                bonusTimeLimit,
                initialWage,
                chainData,
                requiredLicenses
            );
            staticShuntingLoadJobDefinition.carsPerStartingTrack = carsPerStartingTrack;
            staticShuntingLoadJobDefinition.destinationTrack = destTrack;
            staticShuntingLoadJobDefinition.loadData = loadData;
            staticShuntingLoadJobDefinition.loadMachine = loadMachine;
            staticShuntingLoadJobDefinition.forceCorrectCargoStateOnCars = forceCorrectCargoStateOnCars;
            jobChainController.AddJobDefinitionToChain(staticShuntingLoadJobDefinition);

            return jobChainController;
        }
    }
}