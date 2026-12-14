// State and handlers for the "Android game (APK + OBB)" section of the Commands page.
// commands_page.js includes this object as a mixin, so this file must be loaded first.
const androidImportMixin = {
	data() {
		return {
			android_apk_path: '',
			android_obb_paths: [],
			android_report: null,
			android_validating: false,
			android_request_failed: false,
			android_request_id: 0
		}
	},
	computed: {
		androidCanLoad() {
			return this.android_report !== null && this.android_report.canLoad && !this.android_validating;
		}
	},
	methods: {
		handleAndroidInputChange() {
			// Loading stays disabled until the files that are shown have been checked.
			this.android_validating = true;
			if (this.androidDebouncedInput) {
				clearTimeout(this.androidDebouncedInput);
			}
			this.androidDebouncedInput = setTimeout(() => this.validateAndroidFiles(), 300);
		},
		async validateAndroidFiles() {
			// Only the answer to the latest request is shown, even if an older one arrives later.
			const requestId = ++this.android_request_id;
			if (this.android_apk_path.trim() === '' && this.android_obb_paths.every(obb => obb.trim() === '')) {
				this.android_report = null;
				this.android_request_failed = false;
				this.android_validating = false;
				return;
			}

			const body = new URLSearchParams();
			body.append('Apk', this.android_apk_path);
			for (const obb of this.android_obb_paths) {
				if (obb.trim() !== '') {
					body.append('Obb', obb);
				}
			}

			try {
				const response = await fetch('/Android/Validate', { method: 'POST', body: body });
				if (!response.ok) {
					throw new Error(`HTTP ${response.status}`);
				}
				const report = await response.json();
				if (requestId === this.android_request_id) {
					this.android_report = report;
					this.android_request_failed = false;
				}
			} catch (error) {
				console.error('Error validating the Android files:', error);
				if (requestId === this.android_request_id) {
					this.android_report = null;
					this.android_request_failed = true;
				}
			} finally {
				if (requestId === this.android_request_id) {
					this.android_validating = false;
				}
			}
		},
		async selectAndroidFile() {
			try {
				const response = await fetch(`/Dialogs/OpenFile`);
				return await response.json();
			} catch (error) {
				console.error('Error fetching data:', error);
				return '';
			}
		},
		async handleAndroidSelectApk() {
			const path = await this.selectAndroidFile();
			if (path) {
				this.android_apk_path = path;
				this.handleAndroidInputChange();
			}
		},
		async handleAndroidSelectObb(index) {
			const path = await this.selectAndroidFile();
			if (path) {
				this.android_obb_paths[index] = path;
				this.handleAndroidInputChange();
			}
		},
		handleAndroidAddObb() {
			this.android_obb_paths.push('');
		},
		handleAndroidRemoveObb(index) {
			this.android_obb_paths.splice(index, 1);
			this.handleAndroidInputChange();
		}
	}
}
