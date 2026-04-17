document.addEventListener('DOMContentLoaded', function () {
    const rejectButtons = document.querySelectorAll('.btn-reject-ot');

    rejectButtons.forEach(button => {
        button.addEventListener('click', function () {
            const requestId = this.getAttribute('data-id');
            const employeeName = this.getAttribute('data-name');
            const tokenElement = document.querySelector('input[name="__RequestVerificationToken"]');

            if (!tokenElement) {
                alert("Thiếu mã xác thực bảo mật (AntiForgeryToken). Vui lòng thêm @Html.AntiForgeryToken() vào trang.");
                return;
            }

            Swal.fire({
                title: 'Từ chối tăng ca',
                text: "Lý do từ chối đơn của " + employeeName + ":",
                input: 'textarea',
                inputPlaceholder: 'Nhập lý do tại đây...',
                icon: 'warning',
                showCancelButton: true,
                confirmButtonColor: '#dc3545',
                cancelButtonColor: '#6c757d',
                confirmButtonText: 'Xác nhận từ chối',
                cancelButtonText: 'Hủy',
                inputValidator: (value) => {
                    if (!value) {
                        return 'Bạn cần nhập lý do để nhân viên được biết!'
                    }
                }
            }).then((result) => {
                if (result.isConfirmed) {
                    const form = document.createElement('form');
                    form.method = 'POST';
                    form.action = '/HumanResources/RejectAttendanceRequest';

                    form.appendChild(createHiddenInput('id', requestId));
                    form.appendChild(createHiddenInput('reason', result.value));
                    form.appendChild(createHiddenInput('__RequestVerificationToken', tokenElement.value));

                    document.body.appendChild(form);
                    form.submit();
                }
            });
        });
    });

    function createHiddenInput(name, value) {
        const input = document.createElement('input');
        input.type = 'hidden';
        input.name = name;
        input.value = value;
        return input;
    }
});
