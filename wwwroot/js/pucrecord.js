function showAddPUCRecordModal() {
    $.get('/Vehicle/GetAddPUCRecordPartialView', function (data) {
        $("#pucRecordModalContent").html(data);
        configurePUCDatePickers();
        initTagSelector($("#pucTag"));
        $("#pucRecordModal").modal('show');
    });
}

function showEditPUCRecordModal(pucRecordId, invalidCache) {
    $.get(`/Vehicle/GetPUCRecordForEditById?pucRecordId=${pucRecordId}`, function (data) {
        $("#pucRecordModalContent").html(data);
        configurePUCDatePickers();
        initTagSelector($("#pucTag"));
        if (invalidCache) {
            $(".cached-banner").show();
        }
        $("#pucRecordModal").modal('show');
    });
}

function hideAddPUCRecordModal() {
    $("#pucRecordModal").modal('hide');
}

function configurePUCDatePickers() {
    var datePattern = getShortDatePattern().pattern;
    var weekStart = getGlobalConfig().firstDayOfWeek;
    $("#pucTestDate").datepicker({ format: datePattern, autoclose: true, todayHighlight: true, weekStart: weekStart });
    $("#pucExpiryDate").datepicker({ format: datePattern, autoclose: true, todayHighlight: true, weekStart: weekStart });
    $("#pucValidityPeriod, #pucTestDate").on("change", updatePUCExpiryDate);
    $("#pucExpiryDate").on("input changeDate", function () {
        $("#pucValidityPeriod").val("");
    });
}

function updatePUCExpiryDate() {
    const months = Number($("#pucValidityPeriod").val());
    if (!months) {
        return;
    }

    const testDateInput = $("#pucTestDate");
    testDateInput.datepicker("update");
    const expiryDate = testDateInput.datepicker("getDate");
    if (!expiryDate) {
        $("#pucExpiryDate").datepicker("update", "");
        return;
    }

    const testDay = expiryDate.getDate();
    expiryDate.setDate(1);
    expiryDate.setMonth(expiryDate.getMonth() + months + 1, 0);
    expiryDate.setDate(Math.min(testDay, expiryDate.getDate()));
    $("#pucExpiryDate").datepicker("update", expiryDate);
}

function savePUCRecordToVehicle(isEdit) {
    var vehicleId = GetVehicleId().vehicleId;
    var certificateNumber = $("#pucCertificateNumber").val().trim();
    var testCenter = $("#pucTestCenter").val().trim();
    var testDate = $("#pucTestDate").val().trim();
    var expiryDate = $("#pucExpiryDate").val().trim();
    var notes = $("#pucNotes").val().trim();
    var tags = $("#pucTag").val();
    var reminderRecordId = recurringReminderRecordId;

    if (!testDate || !expiryDate) {
        errorToast(getTranslation("Test Date and Expiry Date are required"));
        return;
    }

    var pucRecordId = isEdit ? getPUCRecordModelData().id : 0;

    var pucRecordInput = {
        id: pucRecordId,
        vehicleId: vehicleId,
        certificateNumber: certificateNumber,
        testCenter: testCenter,
        testDate: testDate,
        expiryDate: expiryDate,
        notes: notes,
        files: uploadedFiles,
        tags: tags ? tags : [],
        reminderRecordId: reminderRecordId
    };

    doSavePUC(pucRecordInput, !isEdit && $("#addPUCReminderCheck").is(':checked'));
}

function doSavePUC(data, addReminder) {
    sloader.show();
    $.post('/Vehicle/SavePUCRecordToVehicleId', data, function (response) {
        if (response.success) {
            if (addReminder) {
                addReminderForPUC(data.vehicleId, data.certificateNumber, data.expiryDate);
            }
            hideAddPUCRecordModal();
            getVehiclePUCRecords(GetVehicleId().vehicleId);
        } else {
            errorToast(response.message || genericErrorMessage());
        }
    }).fail(function () {
        errorToast(genericErrorMessage());
    }).always(function () {
        sloader.hide();
    });
}

function addReminderForPUC(vehicleId, certificateNumber, expiryDate) {
    var reminderData = {
        vehicleId: vehicleId,
        description: "PUC Renewal" + (certificateNumber ? ": " + certificateNumber : ""),
        date: expiryDate,
        metric: "Date",
        isRecurring: false
    };
    const showReminderError = () => errorToast(getTranslation("PUC record saved, but the expiry reminder could not be added."));
    $.post('/Vehicle/SaveReminderRecordToVehicleId', reminderData, function (response) {
        if (!response.success) {
            showReminderError();
        }
    }).fail(showReminderError);
}

function deletePUCRecord(pucRecordId) {
    Swal.fire({
        title: getTranslation("Delete PUC Record?"),
        text: getTranslation("This action cannot be undone."),
        icon: 'warning',
        showCancelButton: true,
        confirmButtonColor: '#d33',
        confirmButtonText: getTranslation("Delete")
    }).then((result) => {
        if (result.isConfirmed) {
            $.post(`/Vehicle/DeletePUCRecordById?pucRecordId=${pucRecordId}`, function (response) {
                if (response.success) {
                    hideAddPUCRecordModal();
                    getVehiclePUCRecords(GetVehicleId().vehicleId);
                } else {
                    errorToast(response.message || genericErrorMessage());
                }
            });
        }
    });
}
