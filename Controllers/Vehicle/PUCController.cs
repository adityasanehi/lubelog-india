using CarCareTracker.Filter;
using CarCareTracker.Helper;
using CarCareTracker.Models;
using Microsoft.AspNetCore.Mvc;

namespace CarCareTracker.Controllers
{
    public partial class VehicleController
    {
        [TypeFilter(typeof(CollaboratorFilter))]
        [HttpGet]
        public IActionResult GetPUCRecordsByVehicleId(int vehicleId)
        {
            var result = _pucRecordDataAccess.GetPUCRecordsByVehicleId(vehicleId);
            bool _useDescending = _config.GetUserConfig(User).UseDescending;
            // Current record (latest expiry) always first, remaining follow sort preference
            var current = result.OrderByDescending(x => x.ExpiryDate).FirstOrDefault();
            var rest = result.Where(x => x.Id != current?.Id);
            rest = _useDescending ? rest.OrderByDescending(x => x.ExpiryDate) : rest.OrderBy(x => x.ExpiryDate);
            result = current != null ? new[] { current }.Concat(rest).ToList() : rest.ToList();
            return PartialView("PUC/_PUCRecords", result);
        }

        [HttpPost]
        public IActionResult SavePUCRecordToVehicleId(PUCRecordInput pucRecord)
        {
            if (!_userLogic.UserCanEditVehicle(GetUserID(), pucRecord.VehicleId, HouseholdPermission.Edit))
                return Json(OperationResponse.Failed("Access Denied"));
            if (!DateTime.TryParse(pucRecord.TestDate, out var testDate) ||
                !DateTime.TryParse(pucRecord.ExpiryDate, out var expiryDate) || expiryDate.Date < testDate.Date)
                return Json(OperationResponse.Failed("Enter valid test and expiry dates. The expiry date must be on or after the test date."));

            pucRecord.Files = pucRecord.Files.Select(x => new UploadedFiles { Name = x.Name, Location = _fileHelper.MoveFileFromTemp(x.Location, "documents/") }).ToList();
            var record = pucRecord.ToPUCRecord(testDate, expiryDate);
            if (!_pucRecordDataAccess.SavePUCRecordToVehicle(record))
                return Json(OperationResponse.Failed(StaticHelper.GenericErrorMessage));

            foreach (int reminderRecordId in pucRecord.ReminderRecordId)
                PushbackRecurringReminderRecordWithChecks(reminderRecordId, expiryDate, null);

            if (pucRecord.Id == 0)
            {
                var existingReminders = _reminderRecordDataAccess.GetReminderRecordsByVehicleId(pucRecord.VehicleId);
                foreach (var reminder in existingReminders.Where(x => x.Description.StartsWith("PUC Renewal")))
                    _reminderRecordDataAccess.DeleteReminderRecordById(reminder.Id);
            }
            return Json(OperationResponse.Succeed());
        }

        [HttpGet]
        public IActionResult GetAddPUCRecordPartialView()
        {
            return PartialView("PUC/_PUCRecordModal", new PUCRecordInput());
        }

        [HttpGet]
        public IActionResult GetPUCRecordForEditById(int pucRecordId)
        {
            var result = _pucRecordDataAccess.GetPUCRecordById(pucRecordId);
            if (!_userLogic.UserCanEditVehicle(GetUserID(), result.VehicleId, HouseholdPermission.View))
                return Redirect("/Error/Unauthorized");
            var convertedResult = new PUCRecordInput
            {
                Id = result.Id,
                VehicleId = result.VehicleId,
                CertificateNumber = result.CertificateNumber,
                TestCenter = result.TestCenter,
                TestDate = result.TestDate.ToShortDateString(),
                ExpiryDate = result.ExpiryDate.ToShortDateString(),
                Notes = result.Notes,
                Files = result.Files,
                Tags = result.Tags
            };
            return PartialView("PUC/_PUCRecordModal", convertedResult);
        }

        private OperationResponse DeletePUCRecordWithChecks(int pucRecordId)
        {
            var existingRecord = _pucRecordDataAccess.GetPUCRecordById(pucRecordId);
            if (!_userLogic.UserCanEditVehicle(GetUserID(), existingRecord.VehicleId, HouseholdPermission.Delete))
                return OperationResponse.Failed("Access Denied");
            var result = _pucRecordDataAccess.DeletePUCRecordById(existingRecord.Id);
            return OperationResponse.Conditional(result, string.Empty, StaticHelper.GenericErrorMessage);
        }

        [HttpPost]
        public IActionResult DeletePUCRecordById(int pucRecordId)
        {
            return Json(DeletePUCRecordWithChecks(pucRecordId));
        }
    }
}
