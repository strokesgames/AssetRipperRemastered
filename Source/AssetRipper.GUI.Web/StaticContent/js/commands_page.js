const { createApp } = Vue

const app = createApp({
	mixins: typeof androidImportMixin === 'undefined' ? [] : [androidImportMixin],
	data() {
		return {
			load_path: '',
			load_path_exists: false,
			export_path: '',
			export_path_has_files: false,
			create_subfolder: false,
			repair_path: '',
			repair_path_is_export: false,
			repair_path_is_wrong: false,
			repair_submitted: false,
			export_status: { id: 0, state: 'Idle', phase: '', current: 0, total: 0, failed: 0, destination: null, message: null, skipped_count: 0, skipped: null, repair: null },
			export_panel_visible: false,
			export_job_seen: false,
			export_submitting: false,
			export_start_id: 0
		}
	},
	computed: {
		export_active() {
			return ['Running', 'Pausing', 'Paused', 'Cancelling', 'Finalizing'].includes(this.export_status.state);
		},
		export_indeterminate() {
			if (!this.export_job_seen) {
				return this.export_submitting;
			}
			return this.export_active && (this.export_status.total <= 0 || this.export_status.state === 'Finalizing');
		},
		export_percent() {
			const status = this.export_status;
			if (this.export_job_seen && status.total > 0) {
				return Math.min(100, Math.floor(status.current * 100 / status.total));
			}
			return this.export_indeterminate ? 100 : 0;
		},
		export_can_pause() {
			return this.export_job_seen && this.export_status.state === 'Running';
		},
		export_can_resume() {
			return this.export_job_seen && ['Pausing', 'Paused'].includes(this.export_status.state);
		},
		export_can_cancel() {
			return this.export_job_seen && ['Running', 'Pausing', 'Paused'].includes(this.export_status.state);
		}
	},
	async mounted() {
		// Export forms are posted from script, so this page can show the progress while the export runs.
		// Without scripts, the forms are submitted normally.
		document.getElementById('app').addEventListener('submit', this.handleExportSubmit);
		try {
			const status = await this.fetchExportStatus();
			if (['Running', 'Pausing', 'Paused', 'Cancelling', 'Finalizing'].includes(status.state)) {
				// An export that was started elsewhere, such as in another tab, is still running.
				this.applyExportStatus(status);
				this.export_panel_visible = true;
				this.pollExportStatus();
			} else if (status.state === 'Succeeded' && status.destination && await this.fetchIsExport(status.destination)) {
				this.repair_path = status.destination;
				this.repair_path_is_export = true;
			}
		} catch (error) {
			console.error('Error fetching data:', error);
		}
	},
	methods: {
		handleExportSubmit(event) {
			const form = event.target;
			if (!(form instanceof HTMLFormElement)) {
				return;
			}
			const action = new URL(form.action, window.location.href).pathname;
			if (action !== '/Export/UnityProject' && action !== '/Export/PrimaryContent' && action !== '/Export/UnityPackage' && action !== '/Export/Repair') {
				return;
			}
			event.preventDefault();
			if (this.export_submitting || this.export_active) {
				return;
			}
			this.submitExport(form);
		},
		async submitExport(form) {
			this.repair_submitted = new URL(form.action, window.location.href).pathname === '/Export/Repair';
			this.export_submitting = true;
			this.export_job_seen = false;
			this.export_panel_visible = true;
			try {
				this.export_start_id = (await this.fetchExportStatus()).id;
			} catch (error) {
				// Without the status the panel cannot follow the export, so submit the form the plain way.
				console.error('Error fetching data:', error);
				this.export_submitting = false;
				this.export_panel_visible = false;
				form.submit();
				return;
			}
			this.pollExportStatus();
			let posted = true;
			try {
				// The server answers with a redirect once the export is over. It is not followed; the page navigates below.
				await fetch(form.action, { method: 'POST', body: new URLSearchParams(new FormData(form)), redirect: 'manual' });
			} catch (error) {
				console.error('Error posting data:', error);
				posted = false;
			}
			this.export_submitting = false;
			let status = null;
			try {
				status = await this.fetchExportStatus();
				while (!posted && status.id > this.export_start_id && ['Running', 'Pausing', 'Paused', 'Cancelling', 'Finalizing'].includes(status.state)) {
					// The request failed while the export still runs, for example because the browser stopped waiting for the answer.
					// Keep following the export, so the page does not leave while it is still running.
					this.applyExportStatus(status);
					await new Promise(resolve => setTimeout(resolve, 500));
					status = await this.fetchExportStatus();
				}
			} catch (error) {
				console.error('Error fetching data:', error);
				status = null;
			}
			if (status !== null && status.id > this.export_start_id && (status.state === 'Cancelled' || status.state === 'Failed' || status.failed > 0 || status.skipped_count > 0 || status.repair)) {
				// Stay on this page, so the outcome stays visible, also when the export finished but left something out or changed it, and always after a repair.
				this.applyExportStatus(status);
				return;
			}
			window.location.href = '/';
		},
		pollExportStatus() {
			if (this.exportPollTimer) {
				return;
			}
			const poll = async () => {
				try {
					this.applyExportStatus(await this.fetchExportStatus());
				} catch (error) {
					console.error('Error fetching data:', error);
				}
				this.exportPollTimer = this.export_submitting || this.export_active ? setTimeout(poll, 500) : null;
			};
			this.exportPollTimer = setTimeout(poll, 0);
		},
		applyExportStatus(status) {
			if (this.export_submitting && status.id <= this.export_start_id) {
				// The export of this submission has not started yet, for example while the confirmation dialog is open.
				return;
			}
			this.export_status = status;
			this.export_job_seen = true;
		},
		async pauseExport() {
			await this.postExportCommand('/Export/Pause');
		},
		async resumeExport() {
			await this.postExportCommand('/Export/Resume');
		},
		async cancelExport() {
			await this.postExportCommand('/Export/Cancel');
		},
		async postExportCommand(url) {
			try {
				const response = await fetch(url, { method: 'POST' });
				this.applyExportStatus(await response.json());
			} catch (error) {
				console.error('Error posting data:', error);
			}
		},
		async fetchExportStatus() {
			const response = await fetch('/Export/Status', { cache: 'no-store' });
			return await response.json();
		},
		async handleLoadPathChange() {
			// Add a debounce mechanism to avoid too many requests in a short time
			if (this.debouncedInput) {
				clearTimeout(this.debouncedInput);
			}

			this.debouncedInput = setTimeout(async () => {
				try {
					this.load_path_exists = await this.fetchDirectoryExists(this.load_path) || await this.fetchFileExists(this.load_path);
				} catch (error) {
					console.error('Error fetching data:', error);
				}
			}, 300); // Adjust the debounce time as needed (300 milliseconds in this example)
		},
		async handleExportPathChange() {
			// Add a debounce mechanism to avoid too many requests in a short time
			if (this.debouncedInput) {
				clearTimeout(this.debouncedInput);
			}

			this.debouncedInput = setTimeout(async () => {
				try {
					if (this.create_subfolder) {
						this.export_path_has_files = false;
					} else {
						this.export_path_has_files = await this.fetchDirectoryExists(this.export_path) && !(await this.fetchDirectoryEmpty(this.export_path));
					}
				} catch (error) {
					console.error('Error fetching data:', error);
				}
			}, 300); // Adjust the debounce time as needed (300 milliseconds in this example)
		},
		async handleRepairPathChange() {
			// Add a debounce mechanism to avoid too many requests in a short time
			if (this.debouncedRepairInput) {
				clearTimeout(this.debouncedRepairInput);
			}

			this.debouncedRepairInput = setTimeout(async () => {
				try {
					// Windows copies a path with quotes around it. The server takes them off too.
					const path = this.repair_path.trim().replace(/^"(.*)"$/, '$1');
					this.repair_path_is_export = await this.fetchIsExport(path);
					this.repair_path_is_wrong = path !== '' && !this.repair_path_is_export;
				} catch (error) {
					console.error('Error fetching data:', error);
				}
			}, 300); // Adjust the debounce time as needed (300 milliseconds in this example)
		},
		async handleSelectLoadFile() {
			// Add a debounce mechanism to avoid too many requests in a short time
			if (this.debouncedInput) {
				clearTimeout(this.debouncedInput);
			}

			this.debouncedInput = setTimeout(async () => {
				try {
					const response = await fetch(`/Dialogs/OpenFile`);
					this.load_path = await response.json();
				} catch (error) {
					console.error('Error fetching data:', error);
				}
				await this.handleLoadPathChange();
			}, 300); // Adjust the debounce time as needed (300 milliseconds in this example)
		},
		async handleSelectLoadFolder() {
			// Add a debounce mechanism to avoid too many requests in a short time
			if (this.debouncedInput) {
				clearTimeout(this.debouncedInput);
			}

			this.debouncedInput = setTimeout(async () => {
				try {
					const response = await fetch(`/Dialogs/OpenFolder`);
					this.load_path = await response.json();
				} catch (error) {
					console.error('Error fetching data:', error);
				}
				await this.handleLoadPathChange();
			}, 300); // Adjust the debounce time as needed (300 milliseconds in this example)
		},
		async handleSelectExportFolder() {
			// Add a debounce mechanism to avoid too many requests in a short time
			if (this.debouncedInput) {
				clearTimeout(this.debouncedInput);
			}

			this.debouncedInput = setTimeout(async () => {
				try {
					const response = await fetch(`/Dialogs/OpenFolder`);
					this.export_path = await response.json();
				} catch (error) {
					console.error('Error fetching data:', error);
				}
				await this.handleExportPathChange();
			}, 300); // Adjust the debounce time as needed (300 milliseconds in this example)
		},
		async fetchIsExport(path) {
			return path.trim() !== '' && await this.fetchDirectoryExists(`${path}/ExportedProject`);
		},
		async fetchFileExists(path) {
			const response = await fetch(`/IO/File/Exists?Path=${encodeURIComponent(path)}`);
			return await response.json();
		},
		async fetchDirectoryExists(path) {
			const response = await fetch(`/IO/Directory/Exists?Path=${encodeURIComponent(path)}`);
			return await response.json();
		},
		async fetchDirectoryEmpty(path) {
			const response = await fetch(`/IO/Directory/Empty?Path=${encodeURIComponent(path)}`);
			return await response.json();
		},
	}
})

const mountedApp = app.mount('#app')