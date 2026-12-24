# Narin POS Desktop 3.1 · register guide

## Set up the shop

Choose English, Arabic or Sorani Kurdish from the language menu. Catalog entries use the names and barcodes you enter. Create the owner account with a unique password of at least 10 characters. Sample products become real inventory rows in that data folder. Only select them in a trial.

**Do this immediately** — open Team → Generate code. Confirm your password and keep the single-use code somewhere protected and separate from the register. The app shows it once. Issuing a new code or changing the owner's password invalidates it. If locked out, select Recover owner account on the sign-in screen, enter the exact username and code, choose a new password, sign in and generate a replacement code. Without a previously saved code, there is no built-in owner bypass.

- Cashiers can sell, apply fixed discounts, view and reprint receipts, and reconcile their shifts.
- Managers also maintain products, suppliers, orders and stock, issue refunds, enter expenses, see reports and close staff shifts.
- The owner has all permissions and controls staff accounts, password resets, the audit view and backups.

Use Team to add managers or cashiers. To change your own password, use Change password in the sidebar on Windows or your initial on Ubuntu. The owner can set a new password for an active staff member after confirming the owner's password. Disable departed staff. Sessions expire after eight hours or closing the application. Sign out before changing operators. Closing the window leaves an open shift in the database. Press F11 or use the full screen button to toggle full screen.

## Open and operate a shift

1. Choose Shifts → Open shift. Count the starting cash and enter it in IQD. A first sale, refund or drawer expense without a shift opens one at zero. Close the prior day's shift before starting another.
2. Press F2 to select the search field. Scan a barcode with a keyboard-mode USB or Bluetooth scanner configured to append Enter. You can also type a barcode and press Enter, search by name, category or brand, or select an item. On Windows double-click its row or press Add one. Choose Scan with camera or Device scanner to open a continuous scanning session, then use Done scanning when finished. Move a barcode out of the camera's view briefly before scanning the same product again. Allow the register access to the webcam in Windows settings.
3. Use plus and minus for individual pieces, or type the quantity directly in the Windows basket and press Enter. Enter zero to remove a row. For weighted products enter kilograms, for example 0.375 for 375 grams. Selecting that product again sets the total weight of the line. Confirm the displayed weight and price.
4. Press F4 or Take payment. Enter a fixed IQD discount if needed. Empty Discount and Card fields default to zero in the Windows register. For card-only sales put the full discounted total in Card. For mixed payments enter the amount paid by card and the cash actually handed over. The card amount is recorded only. Process it on the separate terminal and confirm success before completing the sale. Do not enter card numbers or security codes.
5. Check the change and select Complete sale once. The application validates prices and quantities in the local database transaction. A stale price or changed stock may require refreshing and scanning again. Closing the window discards the cart. If an operation is interrupted, look up the receipt before starting a new sale.
6. Select Print receipt or enable Print after payment. The Windows receipt includes the Narin logo, an item table and a payment summary. Print dialog is the default. Choose the right paper and driver. To print a copy, open Receipts, choose View and Print receipt. Recent transactions show up to 100 entries.

### Optional direct thermal printing

On Windows, Default printer sends receipts to the normal system driver without prompting. The payment screen also offers ESC/POS raster modes for printers with 384 or 576 printable dots. Use only with a tested, local default receipt printer that accepts raw ESC/POS raster commands. The system default queue receives those jobs without a dialog. Linux and macOS require /usr/bin/lp and a queue accepting raw data. Windows uses the spooler. The chosen mode and automatic print setting persist on this register. To switch back, select Print dialog on the next payment. If paper or printing fails, check the queue and reprint the existing receipt. Never repeat a payment to obtain another print. Cash drawer release and auto-cut are outside this pilot.

## Returns

As owner or manager, open the original sale and choose Return items. Check how much remains eligible and enter the quantities or kilograms. Confirm the displayed cash and card portions. Card reversals must be performed separately. Cash is charged to the operator issuing the refund. Original discounted prices and costs are retained, including rounding across partial returns. Combine very small quantities if they do not reach one IQD.

Returns put stock back on the shelf. Inspect the actual merchandise. Record a separate negative adjustment for a damaged or unsellable return before resuming sales. Do not mix lots with different expiry dates.

## Stock, suppliers and purchase orders

- Add supplier names and phone numbers under Suppliers. Add products under Inventory. Use a unique barcode for every product or expiry batch. Leading zeros are retained. Choose item or kg when creating the product. This unit stays fixed to protect previous receipts. Prices and costs are whole IQD per item or per kg, up to 500,000,000 IQD. Maximum stock is 10,000,000 pieces or 10,000 kg per product.

The checkout and order limits are 1,000 different products per transaction. Each sale line can include up to 100,000 pieces or 10,000 kg, subject to stock. A sale before discounts is limited to 5 quadrillion IQD and combined cash and card tender to 8 quadrillion IQD. Opening cash and a single expense may each be up to 100 trillion IQD.
- Enter category and brand names in the product editor. Existing names appear as suggestions. Use Categories & brands to rename an existing value across matching products.
- Stock on hand is an absolute quantity. For a recount or write-off, edit that count and enter a reason. Check the movement icon or Movements for the signed change, employee, time and receipt number. A low-stock warning includes the threshold itself. The sold-out filter is a subset of low stock.
- Enter the expiry date when relevant. The early warning covers today through seven days ahead. Sale is blocked from the following local calendar day. Use a separate product barcode for each expiry batch.
- In Orders, select New order, choose a supplier, and add one line per product. Prices are purchase costs. Review the pending order before full receipt. Receiving posts all lines together, raises stock and computes a quantity-weighted average cost rounded to whole IQD. Receiving the same order twice is blocked. For partial deliveries, create separate orders for the amounts actually received. Cancel incorrect pending orders. Different expiry dates cannot be merged into an existing positive stock balance.

## Close and review

In Reports select a day, month or year. On Windows enter YYYY-MM-DD, YYYY-MM or YYYY respectively and choose Find. The period above the report controls the export. Add expense records for the current date, including a reason. Check From drawer only if cash was removed from your own till. Other expenses affect the report but leave the cash count unchanged.

- Revenue includes discounts and excludes refunds. Net sales deduct refunds. Gross profit subtracts cost of goods sold and reverses original cost on the return day. After expenses subtracts recorded expenses. These are management figures. No tax, payroll or full accounting ledger is included.
- The Best sellers table ranks by net sales in IQD. Inventory value uses current quantities and current costs, even for earlier report periods.
- Choose a destination in the save dialog. Excel saves a six-sheet workbook. PDF produces a printable, image-based report in the current interface language. Store exports outside public folders.
- Close each shift after counting cash. Expected cash is opening cash plus cash sales, minus cash refunds and drawer expenses. The difference is counted cash minus expected cash. Compare each shift with the day report and terminal receipts. Resolve unexplained differences before handing over the drawer. The owner can review Audit for operator actions.

Create a verified backup after closing. Use the installation guide for external backup and recovery instructions.

## Trial example

With a new sample store, scan 1001 twice and select White bread. The sale is 4,000 IQD. Enter 5,000 cash and verify 1,000 change. Refund one milk. Net sales should be 2,500 IQD and gross profit 750 IQD. Stock should show 31 milk and 17 bread. A shift with zero opening cash and no other activity should reconcile to 2,500 IQD.
