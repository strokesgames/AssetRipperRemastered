// Shows the update notice at the top of the page when the startup check found a newer AssetRipperRemastered release.
// The server writes the bar hidden; it stays hidden while the check runs, when it failed or is turned off, and once dismissed.
(function () {
	'use strict';

	const notice = document.getElementById('update-notice');
	if (!notice) {
		return;
	}

	const statusUrl = notice.getAttribute('data-status-url');
	const storageKey = 'assetripper-remastered-update-notice-dismissed';
	// The check gives up after about five seconds, so a few retries are enough to see its result on the first page.
	const maxAttempts = 10;
	const retryDelayMilliseconds = 1000;

	function isDismissed(version) {
		try {
			return window.sessionStorage.getItem(storageKey) === version;
		} catch (error) {
			return false;
		}
	}

	function dismiss(version) {
		notice.hidden = true;
		try {
			window.sessionStorage.setItem(storageKey, version);
		} catch (error) {
			// Without sessionStorage the bar still closes; it only comes back on the next page.
		}
	}

	function isUsable(status) {
		return status !== null
			&& typeof status === 'object'
			&& status.updateAvailable === true
			&& typeof status.message === 'string'
			&& typeof status.latestVersion === 'string'
			&& typeof status.releaseUrl === 'string'
			&& status.releaseUrl.startsWith('https://github.com/');
	}

	function show(status) {
		if (isDismissed(status.latestVersion)) {
			return;
		}
		notice.querySelector('.update-notice-message').textContent = status.message;
		notice.querySelector('.update-notice-link').href = status.releaseUrl;
		notice.querySelector('.update-notice-dismiss').addEventListener('click', function () {
			dismiss(status.latestVersion);
		});
		notice.hidden = false;
	}

	async function poll(attempt) {
		let status;
		try {
			const response = await fetch(statusUrl, { cache: 'no-store' });
			if (!response.ok) {
				return;
			}
			status = await response.json();
		} catch (error) {
			return;
		}

		if (status && status.state === 'Pending') {
			if (attempt < maxAttempts) {
				setTimeout(function () {
					poll(attempt + 1);
				}, retryDelayMilliseconds);
			}
			return;
		}

		if (isUsable(status)) {
			show(status);
		}
	}

	poll(1);
})();
